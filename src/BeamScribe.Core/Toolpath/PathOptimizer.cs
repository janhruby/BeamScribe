using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using BeamScribe.Core.Geometry;

namespace BeamScribe.Core.Toolpath;

public static class PathOptimizer
{
    /// <summary>
    /// Orders closed contours so inner holes always cut before enclosing outer contours (PolyTree post-order),
    /// with nearest-neighbor sorting among siblings at each hierarchy level.
    /// Open polylines are sorted by nearest-neighbor (and reversed when endpoint is closer).
    /// </summary>
    public static List<Polyline2D> OptimizeLineOrder(
        IEnumerable<Polyline2D> closedPolylines,
        IEnumerable<Polyline2D> openPolylines,
        Point2D startHeadPos)
    {
        var ordered = new List<Polyline2D>();
        var head = startHeadPos;

        var closedList = closedPolylines.Where(p => p.IsClosed && p.Points.Count >= 3).ToList();
        if (closedList.Count > 0)
        {
            var tree = Clipper2Helper.BuildContainmentTree(Clipper2Helper.ToPaths64(closedList));
            head = EmitTreeChildrenNearestFirst(tree, head, ordered);
        }

        var remainingOpen = openPolylines.Where(p => p.Points.Count >= 2).Select(p => p.Clone()).ToList();
        while (remainingOpen.Count > 0)
        {
            int bestIdx = 0;
            bool reverse = false;
            double bestDistSq = double.PositiveInfinity;

            for (int i = 0; i < remainingOpen.Count; i++)
            {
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

            var chosen = remainingOpen[bestIdx];
            remainingOpen.RemoveAt(bestIdx);
            if (reverse)
            {
                chosen.Points.Reverse();
            }
            ordered.Add(chosen);
            head = chosen.Points[^1];
        }

        return ordered;
    }

    private static Point2D EmitTreeChildrenNearestFirst(PolyPath64 parentNode, Point2D head, List<Polyline2D> output)
    {
        // First order sibling subtrees greedily by entry point
        var pending = new List<PolyPath64>(parentNode.Count);
        for (int i = 0; i < parentNode.Count; i++)
        {
            pending.Add(parentNode[i]);
        }

        while (pending.Count > 0)
        {
            int bestIdx = 0;
            double bestDistSq = double.PositiveInfinity;

            for (int i = 0; i < pending.Count; i++)
            {
                var cand = pending[i];
                var pt = GetRepresentativePoint(cand);
                double d = head.DistanceSquaredTo(pt);
                if (d < bestDistSq)
                {
                    bestDistSq = d;
                    bestIdx = i;
                }
            }

            var chosen = pending[bestIdx];
            pending.RemoveAt(bestIdx);

            // Post-order: emit all children (holes / inner islands) BEFORE this node's polygon
            if (chosen.Count > 0)
            {
                head = EmitTreeChildrenNearestFirst(chosen, head, output);
            }

            if (chosen.Polygon is { Count: >= 3 })
            {
                var poly = Clipper2Helper.ToPolyline2D(chosen.Polygon, isClosed: true);
                RotateStartVertexNearest(poly.Points, head);
                output.Add(poly);
                head = poly.Points[0]; // closed loop ends back at its start vertex
            }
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
        if (node.Count > 0)
        {
            return GetRepresentativePoint(node[0]);
        }
        return Point2D.Zero;
    }

    private static void RotateStartVertexNearest(List<Point2D> pts, Point2D head)
    {
        if (pts.Count < 3) return;
        int bestIdx = 0;
        double bestDistSq = head.DistanceSquaredTo(pts[0]);
        for (int i = 1; i < pts.Count; i++)
        {
            double d = head.DistanceSquaredTo(pts[i]);
            if (d < bestDistSq)
            {
                bestDistSq = d;
                bestIdx = i;
            }
        }

        if (bestIdx > 0)
        {
            var rotated = new List<Point2D>(pts.Count);
            rotated.AddRange(pts.Skip(bestIdx));
            rotated.AddRange(pts.Take(bestIdx));
            pts.Clear();
            pts.AddRange(rotated);
        }
    }
}
