using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Toolpath;

public static class HatchFillGenerator
{
    private readonly record struct SweepEdge(
        double YMin,
        double YMax,
        double XAtYMin,
        double InvSlope);

    internal readonly record struct HatchSegment(
        Point2D WorldLeadStart,
        Point2D WorldBurnStart,
        Point2D WorldBurnEnd,
        Point2D WorldLeadEnd);

    internal sealed class PreparedHatchPlan
    {
        public static PreparedHatchPlan Empty { get; } = new(
            Array.Empty<HatchSegment>(),
            Guid.Empty,
            1.0,
            0,
            false,
            1.0);

        private readonly IReadOnlyList<HatchSegment> _segments;
        private readonly Guid _layerId;
        private readonly double _feed;
        private readonly int _powerS;
        private readonly bool _hasOverscan;
        private readonly double _travelSpeedEstimateMmPerMin;

        public PreparedHatchPlan(
            IReadOnlyList<HatchSegment> segments,
            Guid layerId,
            double feed,
            int powerS,
            bool hasOverscan,
            double travelSpeedEstimateMmPerMin)
        {
            _segments = segments;
            _layerId = layerId;
            _feed = feed;
            _powerS = powerS;
            _hasOverscan = hasOverscan;
            _travelSpeedEstimateMmPerMin = travelSpeedEstimateMmPerMin;
        }

        public bool IsEmpty => _segments.Count == 0;

        public List<ToolpathMove> EmitMoves(
            ref Point2D headPos,
            ToolpathLimits limits,
            int moveBudget,
            CancellationToken cancellationToken = default)
        {
            int movesPerSegment = _hasOverscan ? 4 : 2;
            int initialCapacity = _segments.Count == 0
                ? 0
                : (int)Math.Min(Math.Max(0, moveBudget), (long)_segments.Count * movesPerSegment);
            var moves = new List<ToolpathMove>(initialCapacity);
            EmitMovesInto(moves, ref headPos, limits, moveBudget, cancellationToken);
            return moves;
        }

        public void EmitMovesInto(
            List<ToolpathMove> moves,
            ref Point2D headPos,
            ToolpathLimits limits,
            int moveBudget,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(moves);
            ArgumentNullException.ThrowIfNull(limits);
            cancellationToken.ThrowIfCancellationRequested();
            limits.ValidatePoint(headPos);

            if (_segments.Count == 0) return;

            for (int i = 0; i < _segments.Count; i++)
            {
                if ((i & 63) == 0) cancellationToken.ThrowIfCancellationRequested();

                var seg = _segments[i];
                if (headPos.DistanceTo(seg.WorldLeadStart) > 1e-4)
                {
                    AddMove(moves, new ToolpathMove(headPos, seg.WorldLeadStart, IsTravel: true, IsOverscan: false, _travelSpeedEstimateMmPerMin, 0, _layerId), limits, moveBudget);
                }

                if (_hasOverscan)
                {
                    AddMove(moves, new ToolpathMove(seg.WorldLeadStart, seg.WorldBurnStart, IsTravel: false, IsOverscan: true, _feed, 0, _layerId), limits, moveBudget);
                }

                AddMove(moves, new ToolpathMove(seg.WorldBurnStart, seg.WorldBurnEnd, IsTravel: false, IsOverscan: false, _feed, _powerS, _layerId), limits, moveBudget);

                if (_hasOverscan)
                {
                    AddMove(moves, new ToolpathMove(seg.WorldBurnEnd, seg.WorldLeadEnd, IsTravel: false, IsOverscan: true, _feed, 0, _layerId), limits, moveBudget);
                }

                headPos = seg.WorldLeadEnd;
            }
        }
    }

    public static List<ToolpathMove> GenerateHatchMoves(
        IEnumerable<Polyline2D> closedPolylines,
        LaserLayer layer,
        MachineProfile profile,
        ref Point2D headPos,
        ToolpathLimits? limits = null,
        int? maxMoves = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(closedPolylines);
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(profile);
        cancellationToken.ThrowIfCancellationRequested();

        var activeLimits = limits ?? ToolpathLimits.Default;
        int moveBudget = maxMoves ?? activeLimits.MaxTotalMovesPerJob;

        activeLimits.ValidateLayerForToolpath(layer);
        activeLimits.ValidateFinite(profile.TravelSpeedEstimateMmPerMin, nameof(profile.TravelSpeedEstimateMmPerMin));
        activeLimits.ValidatePoint(headPos);

        var plan = PrepareHatchPlan(
            closedPolylines,
            layer,
            profile,
            activeLimits,
            existingMoveCount: 0,
            moveBudget: moveBudget,
            passes: ToolpathLimits.MinPasses,
            cancellationToken: cancellationToken);
        return plan.EmitMoves(ref headPos, activeLimits, moveBudget, cancellationToken);
    }

    internal static PreparedHatchPlan PrepareHatchPlan(
        IEnumerable<Polyline2D> closedPolylines,
        LaserLayer layer,
        MachineProfile profile,
        ToolpathLimits? limits = null,
        int existingMoveCount = 0,
        int? moveBudget = null,
        int passes = ToolpathLimits.MinPasses,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(closedPolylines);
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(profile);
        cancellationToken.ThrowIfCancellationRequested();

        var activeLimits = limits ?? ToolpathLimits.Default;
        int effectiveMoveBudget = moveBudget ?? activeLimits.MaxTotalMovesPerJob;
        int effectivePasses = Math.Max(ToolpathLimits.MinPasses, passes);
        int effectiveExistingMoves = Math.Max(0, existingMoveCount);

        activeLimits.ValidateLayerForToolpath(layer);
        activeLimits.ValidateFinite(profile.TravelSpeedEstimateMmPerMin, nameof(profile.TravelSpeedEstimateMmPerMin));

        var closedList = closedPolylines.Where(p => p.IsClosed && p.Points.Count >= 3).ToList();
        if (closedList.Count == 0) return PreparedHatchPlan.Empty;

        activeLimits.ValidatePolylines(closedList, cancellationToken);

        var normalized = Clipper2Helper.NormalizeClosedPolygons(closedList);
        if (Math.Abs(layer.KerfOffsetMm) > 1e-5)
        {
            normalized = Clipper2Helper.ApplyKerfOffsetNormalized(normalized, layer.KerfOffsetMm);
        }

        if (normalized.Count == 0) return PreparedHatchPlan.Empty;

        double angleDeg = layer.HatchAngleDeg;
        var toLocal = Matrix2D.CreateRotationDegrees(-angleDeg);
        var toWorld = Matrix2D.CreateRotationDegrees(angleDeg);

        double minXBound = double.PositiveInfinity;
        double minYBound = double.PositiveInfinity;
        double maxXBound = double.NegativeInfinity;
        double maxYBound = double.NegativeInfinity;
        int totalVertices = 0;

        foreach (var path in normalized)
        {
            if (path.Count < 3) continue;
            totalVertices += path.Count;
            for (int i = 0; i < path.Count; i++)
            {
                var pt = path[i];
                var local = toLocal.TransformPoint(new Point2D(pt.X / Clipper2Helper.Scale, pt.Y / Clipper2Helper.Scale));
                if (local.X < minXBound) minXBound = local.X;
                if (local.Y < minYBound) minYBound = local.Y;
                if (local.X > maxXBound) maxXBound = local.X;
                if (local.Y > maxYBound) maxYBound = local.Y;
            }
        }

        if (totalVertices == 0) return PreparedHatchPlan.Empty;

        double interval = Math.Max(ToolpathLimits.MinHatchIntervalMm, layer.HatchIntervalMm);
        double minX = minXBound - 1.0;
        double maxX = maxXBound + 1.0;
        double startY = minYBound + interval * 0.5;
        double endY = maxYBound;

        activeLimits.ValidateScaledClipperCoordinate(minX, "X");
        activeLimits.ValidateScaledClipperCoordinate(maxX, "X");
        activeLimits.ValidateScaledClipperCoordinate(startY, "Y");
        activeLimits.ValidateScaledClipperCoordinate(endY, "Y");

        if (startY > endY) return PreparedHatchPlan.Empty;

        double rawScanlineCount = Math.Floor((endY - startY) / interval) + 1.0;
        activeLimits.ValidateScanlineCount(rawScanlineCount, layer.Name);
        int scanlineCount = (int)rawScanlineCount;

        cancellationToken.ThrowIfCancellationRequested();
        var edges = new List<SweepEdge>(totalVertices);
        foreach (var path in normalized)
        {
            int count = path.Count;
            if (count < 3) continue;

            var lastPt = path[count - 1];
            var prev = toLocal.TransformPoint(new Point2D(lastPt.X / Clipper2Helper.Scale, lastPt.Y / Clipper2Helper.Scale));
            for (int j = 0; j < count; j++)
            {
                var pt = path[j];
                var curr = toLocal.TransformPoint(new Point2D(pt.X / Clipper2Helper.Scale, pt.Y / Clipper2Helper.Scale));
                if (prev.Y != curr.Y)
                {
                    if (prev.Y < curr.Y)
                    {
                        edges.Add(new SweepEdge(prev.Y, curr.Y, prev.X, (curr.X - prev.X) / (curr.Y - prev.Y)));
                    }
                    else
                    {
                        edges.Add(new SweepEdge(curr.Y, prev.Y, curr.X, (prev.X - curr.X) / (prev.Y - curr.Y)));
                    }
                }
                prev = curr;
            }
        }

        if (edges.Count == 0) return PreparedHatchPlan.Empty;

        edges.Sort((a, b) => a.YMin.CompareTo(b.YMin));

        int maxS = MachineProfileLimits.ClampMaxSValue(profile.MaxSValue);
        int powerS = Math.Clamp((int)Math.Round(Math.Clamp(layer.PowerPercent, 0, 100) / 100.0 * maxS), 0, maxS);
        double feed = ToolpathLimits.ClampSpeedMmPerMin(layer.SpeedMmPerMin);
        double travelSpeed = MachineProfileLimits.ClampTravelSpeedMmPerMin(profile.TravelSpeedEstimateMmPerMin);
        double overscan = Math.Max(ToolpathLimits.MinOverscanMm, layer.OverscanMm);
        bool hasOverscan = overscan > 1e-4;
        int minMovesPerSegment = hasOverscan ? 3 : 1;
        long minMovesPerSegmentAllPasses = (long)minMovesPerSegment * effectivePasses;
        long remainingMoves = Math.Max(0L, (long)effectiveMoveBudget - effectiveExistingMoves);
        long maxSegmentsWithinBudget = remainingMoves / minMovesPerSegmentAllPasses;
        int initialSegmentCapacity = (int)Math.Min(scanlineCount, maxSegmentsWithinBudget);

        var preparedSegments = new List<HatchSegment>(initialSegmentCapacity);
        var activeEdges = new List<SweepEdge>();
        var intersections = new List<double>();
        int nextEdgeIndex = 0;
        bool leftToRight = true;
        long lastQuantizedY = long.MinValue;

        for (int i = 0; i < scanlineCount; i++)
        {
            if ((i & 255) == 0) cancellationToken.ThrowIfCancellationRequested();

            double y = startY + i * interval;
            if (y > endY)
            {
                break;
            }

            long iy = (long)Math.Round(y * Clipper2Helper.Scale);
            if (iy == lastQuantizedY)
            {
                continue;
            }
            lastQuantizedY = iy;
            double yLocal = iy / Clipper2Helper.Scale;

            while (nextEdgeIndex < edges.Count && edges[nextEdgeIndex].YMin <= yLocal)
            {
                var candidate = edges[nextEdgeIndex++];
                if (candidate.YMax > yLocal)
                {
                    activeEdges.Add(candidate);
                }
            }

            intersections.Clear();
            int writeIndex = 0;
            for (int a = 0; a < activeEdges.Count; a++)
            {
                var edge = activeEdges[a];
                if (edge.YMax <= yLocal)
                {
                    continue;
                }

                activeEdges[writeIndex++] = edge;
                intersections.Add(edge.XAtYMin + (yLocal - edge.YMin) * edge.InvSlope);
            }

            if (writeIndex < activeEdges.Count)
            {
                activeEdges.RemoveRange(writeIndex, activeEdges.Count - writeIndex);
            }

            int pairLimit = intersections.Count & ~1;
            if (pairLimit < 2)
            {
                continue;
            }

            intersections.Sort();

            bool emittedOnRow = false;
            if (leftToRight)
            {
                for (int k = 0; k < pairLimit; k += 2)
                {
                    double segLeft = intersections[k];
                    double segRight = intersections[k + 1];
                    if (segRight - segLeft < 1e-4)
                    {
                        continue;
                    }

                    var localBurnStart = new Point2D(segLeft, yLocal);
                    var localBurnEnd = new Point2D(segRight, yLocal);
                    var localLeadStart = hasOverscan
                        ? new Point2D(segLeft - overscan, yLocal)
                        : localBurnStart;
                    var localLeadEnd = hasOverscan
                        ? new Point2D(segRight + overscan, yLocal)
                        : localBurnEnd;

                    activeLimits.ValidateMoveCount(
                        effectiveExistingMoves + (long)(preparedSegments.Count + 1) * minMovesPerSegmentAllPasses,
                        effectiveMoveBudget);
                    preparedSegments.Add(new HatchSegment(
                        toWorld.TransformPoint(localLeadStart),
                        toWorld.TransformPoint(localBurnStart),
                        toWorld.TransformPoint(localBurnEnd),
                        toWorld.TransformPoint(localLeadEnd)));
                    emittedOnRow = true;
                }
            }
            else
            {
                for (int k = pairLimit - 2; k >= 0; k -= 2)
                {
                    double segLeft = intersections[k];
                    double segRight = intersections[k + 1];
                    if (segRight - segLeft < 1e-4)
                    {
                        continue;
                    }

                    var localBurnStart = new Point2D(segRight, yLocal);
                    var localBurnEnd = new Point2D(segLeft, yLocal);
                    var localLeadStart = hasOverscan
                        ? new Point2D(segRight + overscan, yLocal)
                        : localBurnStart;
                    var localLeadEnd = hasOverscan
                        ? new Point2D(segLeft - overscan, yLocal)
                        : localBurnEnd;

                    activeLimits.ValidateMoveCount(
                        effectiveExistingMoves + (long)(preparedSegments.Count + 1) * minMovesPerSegmentAllPasses,
                        effectiveMoveBudget);
                    preparedSegments.Add(new HatchSegment(
                        toWorld.TransformPoint(localLeadStart),
                        toWorld.TransformPoint(localBurnStart),
                        toWorld.TransformPoint(localBurnEnd),
                        toWorld.TransformPoint(localLeadEnd)));
                    emittedOnRow = true;
                }
            }

            if (emittedOnRow)
            {
                leftToRight = !leftToRight;
            }
        }

        if (preparedSegments.Count == 0) return PreparedHatchPlan.Empty;

        return new PreparedHatchPlan(
            preparedSegments,
            layer.Id,
            feed,
            powerS,
            hasOverscan,
            travelSpeed);
    }

    private static void AddMove(List<ToolpathMove> moves, ToolpathMove move, ToolpathLimits limits, int moveBudget)
    {
        limits.ValidateMoveCount(moves.Count + 1L, moveBudget);
        moves.Add(move);
    }
}
