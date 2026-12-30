using BeamScribe.Core.Geometry;

namespace BeamScribe.Core.Models;

internal static class ShapeHitTestGeometry
{
    public static bool HitTestPolylines(
        IReadOnlyList<Polyline2D> polylines,
        Point2D worldPoint,
        double toleranceMm)
    {
        for (int p = 0; p < polylines.Count; p++)
        {
            var poly = polylines[p];
            var pts = poly.Points;
            if (pts.Count < 2) continue;

            for (int i = 1; i < pts.Count; i++)
            {
                if (PathFlattener.PointToSegmentDistance(worldPoint, pts[i - 1], pts[i]) <= toleranceMm)
                {
                    return true;
                }
            }

            if (poly.IsClosed && pts.Count > 2)
            {
                if (PathFlattener.PointToSegmentDistance(worldPoint, pts[^1], pts[0]) <= toleranceMm)
                {
                    return true;
                }

                if (IsPointInPolygon(worldPoint, pts))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static bool IsPointInPolygon(Point2D p, IReadOnlyList<Point2D> poly)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var pi = poly[i];
            var pj = poly[j];
            bool intersect = ((pi.Y > p.Y) != (pj.Y > p.Y)) &&
                             (p.X < (pj.X - pi.X) * (p.Y - pi.Y) / ((pj.Y - pi.Y) + 1e-15) + pi.X);
            if (intersect)
            {
                inside = !inside;
            }
        }

        return inside;
    }
}
