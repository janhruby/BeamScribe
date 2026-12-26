using System.Threading;
using Clipper2Lib;
using BeamScribe.Core.Geometry;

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
        CancellationToken cancellationToken = default,
        int exactNearestNeighborThreshold = DefaultExactNearestNeighborThreshold)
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
            head = EmitTreeChildrenNearestFirst(tree, head, ordered, cancellationToken, threshold);
        }

        var remainingOpen = new List<Polyline2D>();
        int openScan = 0;
        foreach (var p in openPolylines)
        {
            if ((openScan++ & 1023) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (p.Points.Count >= 2)
            {
                remainingOpen.Add(p);
            }
        }

        int openCount = remainingOpen.Count;
        if (openCount > 0)
        {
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
                        if ((i & 1023) == 0)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                        }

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
                    var chosen = remainingOpen[bestIdx];
                    if (reverse)
                    {
                        chosen = chosen.Reverse();
                    }
                    ordered.Add(chosen);
                    head = chosen.Points[^1];
                }
            }
            else
            {
                var repPoints = new Point2D[openCount];
                for (int i = 0; i < openCount; i++)
                {
                    if ((i & 1023) == 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }

                    var pts = remainingOpen[i].Points;
                    repPoints[i] = new Point2D(
                        (pts[0].X + pts[^1].X) * 0.5,
                        (pts[0].Y + pts[^1].Y) * 0.5);
                }

                var sortedKeys = BuildSpatialOrderKeys(repPoints, cancellationToken);
                for (int k = 0; k < openCount; k++)
                {
                    if ((k & 1023) == 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }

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
        }

        return ordered;
    }

    private static Point2D EmitTreeChildrenNearestFirst(
        PolyPath64 parentNode,
        Point2D head,
        List<Polyline2D> output,
        CancellationToken cancellationToken,
        int exactNearestNeighborThreshold)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int count = parentNode.Count;
        if (count == 0) return head;

        if (count == 1)
        {
            return EmitTreeNodePostOrder(parentNode[0], head, output, cancellationToken, exactNearestNeighborThreshold);
        }

        var repPoints = new Point2D[count];
        for (int i = 0; i < count; i++)
        {
            if ((i & 1023) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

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
                    if ((i & 1023) == 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                    }

                    if (used[i]) continue;
                    double d = head.DistanceSquaredTo(repPoints[i]);
                    if (d < bestDistSq)
                    {
                        bestDistSq = d;
                        bestIdx = i;
                    }
                }

                used[bestIdx] = true;
                head = EmitTreeNodePostOrder(parentNode[bestIdx], head, output, cancellationToken, exactNearestNeighborThreshold);
            }
        }
        else
        {
            var sortedKeys = BuildSpatialOrderKeys(repPoints, cancellationToken);
            for (int k = 0; k < count; k++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int idx = (int)(uint)sortedKeys[k];
                head = EmitTreeNodePostOrder(parentNode[idx], head, output, cancellationToken, exactNearestNeighborThreshold);
            }
        }

        return head;
    }

    private static Point2D EmitTreeNodePostOrder(
        PolyPath64 node,
        Point2D head,
        List<Polyline2D> output,
        CancellationToken cancellationToken,
        int exactNearestNeighborThreshold)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Post-order: emit all children (holes / inner islands) BEFORE this node's polygon
        if (node.Count > 0)
        {
            head = EmitTreeChildrenNearestFirst(node, head, output, cancellationToken, exactNearestNeighborThreshold);
        }

        if (node.Polygon is { Count: >= 3 })
        {
            var poly = CreateRotatedClosedPolyline(node.Polygon, head, cancellationToken);
            output.Add(poly);
            head = poly.Points[0]; // closed loop ends back at its start vertex
        }

        return head;
    }

    private static ulong[] BuildSpatialOrderKeys(Point2D[] points, CancellationToken cancellationToken)
    {
        int count = points.Length;
        double minX = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity;
        double maxY = double.NegativeInfinity;

        for (int i = 0; i < count; i++)
        {
            if ((i & 1023) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            var p = points[i];
            if (double.IsFinite(p.X))
            {
                if (p.X < minX) minX = p.X;
                if (p.X > maxX) maxX = p.X;
            }
            if (double.IsFinite(p.Y))
            {
                if (p.Y < minY) minY = p.Y;
                if (p.Y > maxY) maxY = p.Y;
            }
        }

        double spanX = maxX - minX;
        double spanY = maxY - minY;
        bool validSpanX = double.IsFinite(spanX) && spanX > 1e-9;
        bool validSpanY = double.IsFinite(spanY) && spanY > 1e-9;

        var keys = new ulong[count];
        for (int i = 0; i < count; i++)
        {
            if ((i & 1023) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            var p = points[i];
            uint gx = validSpanX && double.IsFinite(p.X)
                ? (uint)Math.Clamp((p.X - minX) / spanX * 65535.0, 0.0, 65535.0)
                : 0u;
            uint gy = validSpanY && double.IsFinite(p.Y)
                ? (uint)Math.Clamp((p.Y - minY) / spanY * 65535.0, 0.0, 65535.0)
                : 0u;

            uint morton = SpreadBits16(gx) | (SpreadBits16(gy) << 1);
            keys[i] = ((ulong)morton << 32) | (uint)i;
        }

        cancellationToken.ThrowIfCancellationRequested();
        Array.Sort(keys);
        cancellationToken.ThrowIfCancellationRequested();
        return keys;
    }

    private static uint SpreadBits16(uint v)
    {
        v &= 0xFFFFu;
        v = (v | (v << 8)) & 0x00FF00FFu;
        v = (v | (v << 4)) & 0x0F0F0F0Fu;
        v = (v | (v << 2)) & 0x33333333u;
        v = (v | (v << 1)) & 0x55555555u;
        return v;
    }

    private static Point2D GetRepresentativePoint(PolyPath64 node)
    {
        if (node.Polygon is { Count: > 0 })
        {
            var p = node.Polygon[0];
            return new Point2D(p.X / Clipper2Helper.Scale, p.Y / Clipper2Helper.Scale);
        }
        if (node.Count > 0)
        {
            return GetRepresentativePoint(node[0]);
        }
        return Point2D.Zero;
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
            if ((i & 1023) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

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
            int srcIdx = (bestIdx + i) % count;
            var p = polygon[srcIdx];
            rotated[i] = new Point2D(p.X * invScale, p.Y * invScale);
        }

        return new Polyline2D(rotated, isClosed: true, takeOwnership: true);
    }
}
