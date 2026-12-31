using BeamScribe.Core.Geometry;
using Clipper2Lib;

namespace BeamScribe.Core.Toolpath;

public static class PathOptimizer
{
    public const int DefaultExactNearestNeighborThreshold = ToolpathLimits.DefaultMaxExactNearestNeighborPolylines;

    /// <summary>
    /// Orders closed contours so inner holes always cut before enclosing outer contours (PolyTree post-order),
    /// with nearest-neighbor sorting among siblings at each hierarchy level (falling back to O(N log N) spatial
    /// Morton-curve ordering when sibling count exceeds <paramref name="exactNearestNeighborThreshold"/>).
    /// Open polylines are sorted by nearest-neighbor (or Morton-curve order above the threshold) and reversed
    /// when the endpoint is closer.
    /// </summary>
    public static List<Polyline2D> OptimizeLineOrder(
        IEnumerable<Polyline2D> closedPolylines,
        IEnumerable<Polyline2D> openPolylines,
        Point2D startHeadPos,
        int exactNearestNeighborThreshold = DefaultExactNearestNeighborThreshold,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int threshold = Math.Max(0, exactNearestNeighborThreshold);

        var ordered = new List<Polyline2D>();
        var head = startHeadPos;

        var closedList = closedPolylines.Where(p => p.IsClosed && p.Points.Count >= 3).ToList();
        if (closedList.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tree = Clipper2Helper.BuildContainmentTree(Clipper2Helper.ToPaths64(closedList));
            cancellationToken.ThrowIfCancellationRequested();
            head = EmitTreeChildrenNearestFirst(tree, head, ordered, threshold, cancellationToken);
        }

        var remainingOpen = new List<Polyline2D>();
        int openScan = 0;
        foreach (var p in openPolylines)
        {
            if ((openScan++ & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (p.Points.Count >= 2) remainingOpen.Add(p);
        }

        if (remainingOpen.Count > 0)
        {
            OrderOpenPolylines(remainingOpen, head, ordered, threshold, cancellationToken);
        }

        return ordered;
    }

    private static void OrderOpenPolylines(
        List<Polyline2D> remainingOpen,
        Point2D head,
        List<Polyline2D> ordered,
        int threshold,
        CancellationToken cancellationToken)
    {
        int openCount = remainingOpen.Count;
        if (openCount <= threshold)
        {
            var used = new bool[openCount];
            for (int remaining = openCount; remaining > 0; remaining--)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int bestIdx = -1;
                bool reverse = false;
                double bestDistSq = double.PositiveInfinity;

                for (int i = 0; i < openCount; i++)
                {
                    if ((i & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                    if (used[i]) continue;

                    var pts = remainingOpen[i].Points;
                    double dStart = head.DistanceSquaredTo(pts[0]);
                    if (dStart < bestDistSq)
                    {
                        bestDistSq = dStart;
                        bestIdx = i;
                        reverse = false;
                    }

                    double dEnd = head.DistanceSquaredTo(pts[^1]);
                    if (dEnd < bestDistSq)
                    {
                        bestDistSq = dEnd;
                        bestIdx = i;
                        reverse = true;
                    }
                }

                used[bestIdx] = true;
                var chosen = reverse ? remainingOpen[bestIdx].Reverse() : remainingOpen[bestIdx];
                ordered.Add(chosen);
                head = chosen.Points[^1];
            }
            return;
        }

        var repPoints = new Point2D[openCount];
        for (int i = 0; i < openCount; i++)
        {
            if ((i & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            var pts = remainingOpen[i].Points;
            repPoints[i] = new Point2D((pts[0].X + pts[^1].X) * 0.5, (pts[0].Y + pts[^1].Y) * 0.5);
        }

        var sortedKeys = MortonSpatialSorter.BuildSpatialOrderKeys(repPoints, cancellationToken);
        for (int k = 0; k < openCount; k++)
        {
            if ((k & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            int idx = (int)(uint)sortedKeys[k];
            var chosen = remainingOpen[idx];
            var pts = chosen.Points;
            if (head.DistanceSquaredTo(pts[^1]) < head.DistanceSquaredTo(pts[0]))
            {
                chosen = chosen.Reverse();
                pts = chosen.Points;
            }
            ordered.Add(chosen);
            head = pts[^1];
        }
    }

    private static Point2D EmitTreeChildrenNearestFirst(
        PolyPath64 parentNode,
        Point2D head,
        List<Polyline2D> output,
        int exactNearestNeighborThreshold,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int count = parentNode.Count;
        if (count == 0) return head;
        if (count == 1)
        {
            return EmitTreeNodePostOrder(parentNode[0], head, output, exactNearestNeighborThreshold, cancellationToken);
        }

        var repPoints = new Point2D[count];
        for (int i = 0; i < count; i++)
        {
            if ((i & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            repPoints[i] = GetRepresentativePoint(parentNode[i]);
        }

        if (count <= exactNearestNeighborThreshold)
        {
            // Order sibling subtrees greedily by entry point without RemoveAt list shifts
            var used = new bool[count];
            for (int remaining = count; remaining > 0; remaining--)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int bestIdx = -1;
                double bestDistSq = double.PositiveInfinity;

                for (int i = 0; i < count; i++)
                {
                    if ((i & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                    if (used[i]) continue;
                    double d = head.DistanceSquaredTo(repPoints[i]);
                    if (d < bestDistSq)
                    {
                        bestDistSq = d;
                        bestIdx = i;
                    }
                }

                used[bestIdx] = true;
                head = EmitTreeNodePostOrder(parentNode[bestIdx], head, output, exactNearestNeighborThreshold, cancellationToken);
            }
        }
        else
        {
            var sortedKeys = MortonSpatialSorter.BuildSpatialOrderKeys(repPoints, cancellationToken);
            for (int k = 0; k < count; k++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int idx = (int)(uint)sortedKeys[k];
                head = EmitTreeNodePostOrder(parentNode[idx], head, output, exactNearestNeighborThreshold, cancellationToken);
            }
        }

        return head;
    }

    private static Point2D EmitTreeNodePostOrder(
        PolyPath64 node,
        Point2D head,
        List<Polyline2D> output,
        int exactNearestNeighborThreshold,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Post-order: emit all children (holes / inner islands) BEFORE this node's polygon
        if (node.Count > 0)
        {
            head = EmitTreeChildrenNearestFirst(node, head, output, exactNearestNeighborThreshold, cancellationToken);
        }

        if (node.Polygon is { Count: >= 3 })
        {
            var poly = CreateRotatedClosedPolyline(node.Polygon, head, cancellationToken);
            output.Add(poly);
            head = poly.Points[0]; // closed loop ends back at its start vertex
        }

        return head;
    }

    private static Point2D GetRepresentativePoint(PolyPath64 node)
    {
        if (node.Polygon is { Count: > 0 })
        {
            var p = node.Polygon[0];
            return new Point2D(p.X / Clipper2Helper.Scale, p.Y / Clipper2Helper.Scale);
        }
        return node.Count > 0 ? GetRepresentativePoint(node[0]) : Point2D.Zero;
    }

    private static Polyline2D CreateRotatedClosedPolyline(Path64 polygon, Point2D head, CancellationToken cancellationToken)
    {
        int count = polygon.Count;
        int bestIdx = 0;
        double invScale = 1.0 / Clipper2Helper.Scale;
        var first = new Point2D(polygon[0].X * invScale, polygon[0].Y * invScale);
        double bestDistSq = head.DistanceSquaredTo(first);

        for (int i = 1; i < count; i++)
        {
            if ((i & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            var pt = new Point2D(polygon[i].X * invScale, polygon[i].Y * invScale);
            double d = head.DistanceSquaredTo(pt);
            if (d < bestDistSq)
            {
                bestDistSq = d;
                bestIdx = i;
            }
        }

        var rotated = new Point2D[count];
        for (int i = 0; i < count; i++)
        {
            var p = polygon[(bestIdx + i) % count];
            rotated[i] = new Point2D(p.X * invScale, p.Y * invScale);
        }

        return new Polyline2D(rotated, isClosed: true, takeOwnership: true);
    }
}
