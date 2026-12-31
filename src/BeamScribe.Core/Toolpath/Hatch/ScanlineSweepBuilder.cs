using BeamScribe.Core.Geometry;
using Clipper2Lib;

namespace BeamScribe.Core.Toolpath;

internal static class ScanlineSweepBuilder
{
    private readonly record struct SweepEdge(
        double YMin,
        double YMax,
        double XAtYMin,
        double InvSlope);

    public static bool TryComputeLocalBounds(
        Paths64 normalized,
        Matrix2D toLocal,
        out double minXBound,
        out double minYBound,
        out double maxXBound,
        out double maxYBound,
        out int totalVertices)
    {
        minXBound = double.PositiveInfinity;
        minYBound = double.PositiveInfinity;
        maxXBound = double.NegativeInfinity;
        maxYBound = double.NegativeInfinity;
        totalVertices = 0;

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

        return totalVertices > 0;
    }

    public static List<HatchSegment> Sweep(
        Paths64 normalized,
        Matrix2D toLocal,
        Matrix2D toWorld,
        int totalVertices,
        double startY,
        double endY,
        double interval,
        int scanlineCount,
        double overscan,
        bool hasOverscan,
        ToolpathLimits activeLimits,
        int effectiveExistingMoves,
        int effectiveMoveBudget,
        int effectivePasses,
        CancellationToken cancellationToken)
    {
        var edges = BuildSortedEdges(normalized, toLocal, totalVertices);
        if (edges.Count == 0) return [];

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
            if (y > endY) break;

            long iy = (long)Math.Round(y * Clipper2Helper.Scale);
            if (iy == lastQuantizedY) continue;
            lastQuantizedY = iy;
            double yLocal = iy / Clipper2Helper.Scale;

            while (nextEdgeIndex < edges.Count && edges[nextEdgeIndex].YMin <= yLocal)
            {
                var candidate = edges[nextEdgeIndex++];
                if (candidate.YMax > yLocal) activeEdges.Add(candidate);
            }

            intersections.Clear();
            int writeIndex = 0;
            for (int a = 0; a < activeEdges.Count; a++)
            {
                var edge = activeEdges[a];
                if (edge.YMax <= yLocal) continue;

                activeEdges[writeIndex++] = edge;
                intersections.Add(edge.XAtYMin + (yLocal - edge.YMin) * edge.InvSlope);
            }

            if (writeIndex < activeEdges.Count)
            {
                activeEdges.RemoveRange(writeIndex, activeEdges.Count - writeIndex);
            }

            int pairLimit = intersections.Count & ~1;
            if (pairLimit < 2) continue;

            intersections.Sort();

            bool emittedOnRow = false;
            int startIndex = leftToRight ? 0 : pairLimit - 2;
            int step = leftToRight ? 2 : -2;
            double signedOverscan = leftToRight ? overscan : -overscan;

            for (int k = startIndex; k >= 0 && k < pairLimit; k += step)
            {
                double segLeft = intersections[k];
                double segRight = intersections[k + 1];
                if (segRight - segLeft < 1e-4) continue;

                double burnStartX = leftToRight ? segLeft : segRight;
                double burnEndX = leftToRight ? segRight : segLeft;
                var localBurnStart = new Point2D(burnStartX, yLocal);
                var localBurnEnd = new Point2D(burnEndX, yLocal);
                var localLeadStart = hasOverscan ? new Point2D(burnStartX - signedOverscan, yLocal) : localBurnStart;
                var localLeadEnd = hasOverscan ? new Point2D(burnEndX + signedOverscan, yLocal) : localBurnEnd;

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

            if (emittedOnRow) leftToRight = !leftToRight;
        }

        return preparedSegments;
    }

    private static List<SweepEdge> BuildSortedEdges(Paths64 normalized, Matrix2D toLocal, int totalVertices)
    {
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

        edges.Sort((a, b) => a.YMin.CompareTo(b.YMin));
        return edges;
    }
}
