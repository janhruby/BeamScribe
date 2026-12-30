using BeamScribe.Core.Toolpath;
using SkiaSharp;

namespace BeamScribe.Core.Geometry;

public static class PathFlattener
{
    public static List<Polyline2D> FlattenSKPath(
        SKPath path,
        double toleranceMm = 0.05,
        int maxVertices = ToolpathLimits.DefaultMaxFlattenedVertices)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxVertices, 1);

        double effectiveTolerance = double.IsFinite(toleranceMm) && toleranceMm > 0 ? toleranceMm : 0.05;
        var result = new List<Polyline2D>();
        var current = new List<Point2D>();
        var pts = new SKPoint[4];
        int emittedVertices = 0;

        using var iter = path.CreateRawIterator();
        SKPathVerb verb;
        while ((verb = iter.Next(pts)) != SKPathVerb.Done)
        {
            switch (verb)
            {
                case SKPathVerb.Move:
                    FlushCurrent(result, current, isClosed: false);
                    AddPointChecked(current, new Point2D(pts[0].X, pts[0].Y), ref emittedVertices, maxVertices);
                    break;

                case SKPathVerb.Line:
                    AddPointIfDistinct(current, new Point2D(pts[1].X, pts[1].Y), ref emittedVertices, maxVertices);
                    break;

                case SKPathVerb.Quad:
                    FlattenQuad(
                        new Point2D(pts[0].X, pts[0].Y),
                        new Point2D(pts[1].X, pts[1].Y),
                        new Point2D(pts[2].X, pts[2].Y),
                        effectiveTolerance, current, 0, ref emittedVertices, maxVertices);
                    break;

                case SKPathVerb.Conic:
                    FlattenConic(
                        new Point2D(pts[0].X, pts[0].Y),
                        new Point2D(pts[1].X, pts[1].Y),
                        new Point2D(pts[2].X, pts[2].Y),
                        iter.ConicWeight(),
                        effectiveTolerance, current, 0, ref emittedVertices, maxVertices);
                    break;

                case SKPathVerb.Cubic:
                    FlattenCubic(
                        new Point2D(pts[0].X, pts[0].Y),
                        new Point2D(pts[1].X, pts[1].Y),
                        new Point2D(pts[2].X, pts[2].Y),
                        new Point2D(pts[3].X, pts[3].Y),
                        effectiveTolerance, current, 0, ref emittedVertices, maxVertices);
                    break;

                case SKPathVerb.Close:
                    FlushCurrent(result, current, isClosed: true);
                    break;
            }
        }

        FlushCurrent(result, current, isClosed: false);
        return result;
    }

    public static double PointToSegmentDistance(Point2D p, Point2D a, Point2D b)
    {
        double dx = b.X - a.X;
        double dy = b.Y - a.Y;
        double lenSq = dx * dx + dy * dy;
        if (lenSq < 1e-12) return p.DistanceTo(a);
        double t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq;
        t = Math.Clamp(t, 0.0, 1.0);
        return p.DistanceTo(new Point2D(a.X + t * dx, a.Y + t * dy));
    }

    public static List<Polyline2D> AutoJoinOpenPolylines(IEnumerable<Polyline2D> input, double toleranceMm = 0.01)
        => PolylineJoiner.AutoJoinOpenPolylines(input, toleranceMm);

    private static void FlushCurrent(List<Polyline2D> result, List<Point2D> current, bool isClosed)
    {
        if (current.Count >= 2)
        {
            if (isClosed && current.Count > 2 && current[0].DistanceTo(current[^1]) < 1e-4)
            {
                current.RemoveAt(current.Count - 1);
            }
            if (current.Count >= (isClosed ? 3 : 2))
            {
                result.Add(new Polyline2D(current, isClosed));
            }
        }
        current.Clear();
    }

    private static void AddPointIfDistinct(List<Point2D> list, Point2D p, ref int emittedVertices, int maxVertices)
    {
        if (list.Count == 0 || list[^1].DistanceSquaredTo(p) > 1e-10)
        {
            AddPointChecked(list, p, ref emittedVertices, maxVertices);
        }
    }

    private static void AddPointChecked(List<Point2D> list, Point2D p, ref int emittedVertices, int maxVertices)
    {
        if (++emittedVertices > maxVertices)
        {
            throw new ToolpathLimitExceededException(
                nameof(ToolpathLimits.MaxFlattenedVertices),
                $"Flattening path exceeded the maximum allowed budget of {maxVertices} vertices.");
        }

        list.Add(p);
    }

    private static void FlattenQuad(
        Point2D p0, Point2D p1, Point2D p2,
        double tol, List<Point2D> outPts, int depth,
        ref int emittedVertices, int maxVertices)
    {
        double dist = PointToLineDistance(p1, p0, p2);
        if (!double.IsFinite(dist) || dist <= tol || depth >= 12)
        {
            AddPointIfDistinct(outPts, p2, ref emittedVertices, maxVertices);
            return;
        }

        var p01 = Mid(p0, p1);
        var p12 = Mid(p1, p2);
        var p012 = Mid(p01, p12);
        FlattenQuad(p0, p01, p012, tol, outPts, depth + 1, ref emittedVertices, maxVertices);
        FlattenQuad(p012, p12, p2, tol, outPts, depth + 1, ref emittedVertices, maxVertices);
    }

    private static void FlattenConic(
        Point2D p0, Point2D p1, Point2D p2, float w,
        double tol, List<Point2D> outPts, int depth,
        ref int emittedVertices, int maxVertices)
    {
        // Rational quadratic Bezier subdivision
        double dist = PointToLineDistance(p1, p0, p2);
        if (!double.IsFinite(dist) || dist <= tol || depth >= 12)
        {
            AddPointIfDistinct(outPts, p2, ref emittedVertices, maxVertices);
            return;
        }

        double denom = 1.0 + w;
        var p01 = new Point2D((p0.X + w * p1.X) / denom, (p0.Y + w * p1.Y) / denom);
        var p12 = new Point2D((w * p1.X + p2.X) / denom, (w * p1.Y + p2.Y) / denom);
        var q = Mid(p01, p12);
        float wSub = (float)Math.Sqrt((1.0 + w) * 0.5);
        FlattenConic(p0, p01, q, wSub, tol, outPts, depth + 1, ref emittedVertices, maxVertices);
        FlattenConic(q, p12, p2, wSub, tol, outPts, depth + 1, ref emittedVertices, maxVertices);
    }

    private static void FlattenCubic(
        Point2D p0, Point2D p1, Point2D p2, Point2D p3,
        double tol, List<Point2D> outPts, int depth,
        ref int emittedVertices, int maxVertices)
    {
        double d1 = PointToLineDistance(p1, p0, p3);
        double d2 = PointToLineDistance(p2, p0, p3);
        if (!double.IsFinite(d1) || !double.IsFinite(d2) || Math.Max(d1, d2) <= tol || depth >= 12)
        {
            AddPointIfDistinct(outPts, p3, ref emittedVertices, maxVertices);
            return;
        }

        var p01 = Mid(p0, p1);
        var p12 = Mid(p1, p2);
        var p23 = Mid(p2, p3);
        var p012 = Mid(p01, p12);
        var p123 = Mid(p12, p23);
        var p0123 = Mid(p012, p123);

        FlattenCubic(p0, p01, p012, p0123, tol, outPts, depth + 1, ref emittedVertices, maxVertices);
        FlattenCubic(p0123, p123, p23, p3, tol, outPts, depth + 1, ref emittedVertices, maxVertices);
    }

    private static Point2D Mid(Point2D a, Point2D b) => new((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);

    private static double PointToLineDistance(Point2D p, Point2D a, Point2D b)
    {
        double dx = b.X - a.X;
        double dy = b.Y - a.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-9) return p.DistanceTo(a);
        return Math.Abs((p.X - a.X) * dy - (p.Y - a.Y) * dx) / len;
    }
}
