using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Clipper2Lib;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Toolpath;

public static class HatchFillGenerator
{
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

        var plan = PrepareHatchPlan(closedPolylines, layer, profile, activeLimits, cancellationToken);
        return plan.EmitMoves(ref headPos, activeLimits, moveBudget, cancellationToken);
    }

    internal static PreparedHatchPlan PrepareHatchPlan(
        IEnumerable<Polyline2D> closedPolylines,
        LaserLayer layer,
        MachineProfile profile,
        ToolpathLimits? limits = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(closedPolylines);
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(profile);
        cancellationToken.ThrowIfCancellationRequested();

        var activeLimits = limits ?? ToolpathLimits.Default;

        activeLimits.ValidateLayerForToolpath(layer);
        activeLimits.ValidateFinite(profile.TravelSpeedEstimateMmPerMin, nameof(profile.TravelSpeedEstimateMmPerMin));

        var closedList = closedPolylines.Where(p => p.IsClosed && p.Points.Count >= 3).ToList();
        if (closedList.Count == 0) return PreparedHatchPlan.Empty;

        activeLimits.ValidatePolylines(closedList);

        var normalized = Clipper2Helper.NormalizeClosedPolygons(closedList);
        if (Math.Abs(layer.KerfOffsetMm) > 1e-5)
        {
            normalized = Clipper2Helper.ApplyKerfOffsetNormalized(normalized, layer.KerfOffsetMm);
        }

        if (normalized.Count == 0) return PreparedHatchPlan.Empty;

        var polys = Clipper2Helper.ToPolylines2D(normalized, isClosed: true);
        if (polys.Count == 0) return PreparedHatchPlan.Empty;

        double angleDeg = layer.HatchAngleDeg;
        var toLocal = Matrix2D.CreateRotationDegrees(-angleDeg);
        var toWorld = Matrix2D.CreateRotationDegrees(angleDeg);

        var rotatedPolys = polys.Select(p => p.Transform(toLocal)).ToList();
        var rotatedBounds = Rect2D.Empty;
        foreach (var rp in rotatedPolys)
        {
            rotatedBounds = rotatedBounds.Union(rp.GetBounds());
        }
        if (rotatedBounds.IsEmpty) return PreparedHatchPlan.Empty;

        double interval = Math.Max(ToolpathLimits.MinHatchIntervalMm, layer.HatchIntervalMm);
        double minX = rotatedBounds.MinX - 1.0;
        double maxX = rotatedBounds.MaxX + 1.0;
        double startY = rotatedBounds.MinY + interval * 0.5;
        double endY = rotatedBounds.MaxY;

        activeLimits.ValidateScaledClipperCoordinate(minX, "X");
        activeLimits.ValidateScaledClipperCoordinate(maxX, "X");
        activeLimits.ValidateScaledClipperCoordinate(startY, "Y");
        activeLimits.ValidateScaledClipperCoordinate(endY, "Y");

        if (startY > endY) return PreparedHatchPlan.Empty;

        double rawScanlineCount = Math.Floor((endY - startY) / interval) + 1.0;
        activeLimits.ValidateScanlineCount(rawScanlineCount, layer.Name);
        int scanlineCount = (int)rawScanlineCount;

        var scanlines = new Paths64(scanlineCount);
        long minXScaled = (long)Math.Round(minX * Clipper2Helper.Scale);
        long maxXScaled = (long)Math.Round(maxX * Clipper2Helper.Scale);
        for (int i = 0; i < scanlineCount; i++)
        {
            if ((i & 255) == 0) cancellationToken.ThrowIfCancellationRequested();
            double y = startY + i * interval;
            if (y > endY)
            {
                break;
            }
            long iy = (long)Math.Round(y * Clipper2Helper.Scale);
            scanlines.Add(new Path64
            {
                new Point64(minXScaled, iy),
                new Point64(maxXScaled, iy)
            });
        }

        if (scanlines.Count == 0) return PreparedHatchPlan.Empty;

        cancellationToken.ThrowIfCancellationRequested();
        var clipped = Clipper2Helper.ClipOpenScanlines(Clipper2Helper.ToPaths64(rotatedPolys), scanlines);
        if (clipped.Count == 0) return PreparedHatchPlan.Empty;
        cancellationToken.ThrowIfCancellationRequested();

        // Group clipped horizontal segments by quantized Y row
        var rows = new SortedDictionary<long, List<(double X1, double X2)>>();
        int totalSegments = 0;
        foreach (var seg in clipped)
        {
            if (seg.Count < 2) continue;
            long yKey = seg[0].Y;
            double x1 = seg[0].X / Clipper2Helper.Scale;
            double x2 = seg[^1].X / Clipper2Helper.Scale;
            if (Math.Abs(x2 - x1) < 1e-4) continue;
            double left = Math.Min(x1, x2);
            double right = Math.Max(x1, x2);

            if (!rows.TryGetValue(yKey, out var list))
            {
                list = new List<(double, double)>();
                rows[yKey] = list;
            }
            list.Add((left, right));
            totalSegments++;
        }

        if (totalSegments == 0) return PreparedHatchPlan.Empty;

        int maxS = MachineProfileLimits.ClampMaxSValue(profile.MaxSValue);
        int powerS = Math.Clamp((int)Math.Round(Math.Clamp(layer.PowerPercent, 0, 100) / 100.0 * maxS), 0, maxS);
        double feed = ToolpathLimits.ClampSpeedMmPerMin(layer.SpeedMmPerMin);
        double travelSpeed = MachineProfileLimits.ClampTravelSpeedMmPerMin(profile.TravelSpeedEstimateMmPerMin);
        double overscan = Math.Max(ToolpathLimits.MinOverscanMm, layer.OverscanMm);
        bool hasOverscan = overscan > 1e-4;

        var preparedSegments = new List<HatchSegment>(totalSegments);
        bool leftToRight = true;
        foreach (var (yKey, segments) in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double yLocal = yKey / Clipper2Helper.Scale;
            segments.Sort((a, b) => a.X1.CompareTo(b.X1));
            if (!leftToRight)
            {
                segments.Reverse();
            }

            foreach (var (segLeft, segRight) in segments)
            {
                var localBurnStart = leftToRight ? new Point2D(segLeft, yLocal) : new Point2D(segRight, yLocal);
                var localBurnEnd = leftToRight ? new Point2D(segRight, yLocal) : new Point2D(segLeft, yLocal);

                double dir = leftToRight ? 1.0 : -1.0;
                var localLeadStart = hasOverscan
                    ? new Point2D(localBurnStart.X - dir * overscan, yLocal)
                    : localBurnStart;
                var localLeadEnd = hasOverscan
                    ? new Point2D(localBurnEnd.X + dir * overscan, yLocal)
                    : localBurnEnd;

                var worldLeadStart = toWorld.TransformPoint(localLeadStart);
                var worldBurnStart = toWorld.TransformPoint(localBurnStart);
                var worldBurnEnd = toWorld.TransformPoint(localBurnEnd);
                var worldLeadEnd = toWorld.TransformPoint(localLeadEnd);

                preparedSegments.Add(new HatchSegment(worldLeadStart, worldBurnStart, worldBurnEnd, worldLeadEnd));
            }

            leftToRight = !leftToRight;
        }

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
