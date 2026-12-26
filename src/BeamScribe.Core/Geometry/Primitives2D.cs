using System.Collections.ObjectModel;
using BeamScribe.Core.Toolpath;
using SkiaSharp;

namespace BeamScribe.Core.Geometry;

public readonly record struct Point2D(double X, double Y)
{
    public static Point2D Zero => new(0, 0);

    public double DistanceTo(Point2D other)
    {
        double dx = X - other.X;
        double dy = Y - other.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    public double DistanceSquaredTo(Point2D other)
    {
        double dx = X - other.X;
        double dy = Y - other.Y;
        return dx * dx + dy * dy;
    }

    public static Point2D operator +(Point2D a, Point2D b) => new(a.X + b.X, a.Y + b.Y);
    public static Point2D operator -(Point2D a, Point2D b) => new(a.X - b.X, a.Y - b.Y);
    public static Point2D operator *(Point2D a, double s) => new(a.X * s, a.Y * s);
}

public enum AnchorPoint
{
    BottomLeft,
    BottomCenter,
    BottomRight,
    MiddleLeft,
    Center,
    MiddleRight,
    TopLeft,
    TopCenter,
    TopRight
}

public readonly record struct Rect2D(double X, double Y, double Width, double Height)
{
    public static Rect2D Empty => new(0, 0, -1, -1);

    public bool IsEmpty => Width < 0 || Height < 0;
    public double MinX => X;
    public double MinY => Y;
    public double MaxX => X + Width;
    public double MaxY => Y + Height;
    public Point2D Center => new(X + Width * 0.5, Y + Height * 0.5);

    public static Rect2D FromMinMax(double minX, double minY, double maxX, double maxY)
    {
        return new Rect2D(minX, minY, Math.Max(0, maxX - minX), Math.Max(0, maxY - minY));
    }

    public static Rect2D FromPoints(IEnumerable<Point2D> points)
    {
        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;
        bool any = false;

        foreach (var p in points)
        {
            any = true;
            if (p.X < minX) minX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.X > maxX) maxX = p.X;
            if (p.Y > maxY) maxY = p.Y;
        }

        return any ? FromMinMax(minX, minY, maxX, maxY) : Empty;
    }

    public Rect2D Union(Rect2D other)
    {
        if (IsEmpty) return other;
        if (other.IsEmpty) return this;
        return FromMinMax(
            Math.Min(MinX, other.MinX),
            Math.Min(MinY, other.MinY),
            Math.Max(MaxX, other.MaxX),
            Math.Max(MaxY, other.MaxY));
    }

    public Rect2D Inflate(double amount)
    {
        if (IsEmpty) return this;
        return new Rect2D(X - amount, Y - amount, Math.Max(0, Width + 2 * amount), Math.Max(0, Height + 2 * amount));
    }

    public bool Contains(Point2D p)
    {
        if (IsEmpty) return false;
        return p.X >= MinX && p.X <= MaxX && p.Y >= MinY && p.Y <= MaxY;
    }

    public bool Intersects(Rect2D other)
    {
        if (IsEmpty || other.IsEmpty) return false;
        return MinX <= other.MaxX && MaxX >= other.MinX && MinY <= other.MaxY && MaxY >= other.MinY;
    }

    public Point2D GetAnchorPoint(AnchorPoint anchor)
    {
        return anchor switch
        {
            AnchorPoint.BottomLeft => new(MinX, MinY),
            AnchorPoint.BottomCenter => new(MinX + Width * 0.5, MinY),
            AnchorPoint.BottomRight => new(MaxX, MinY),
            AnchorPoint.MiddleLeft => new(MinX, MinY + Height * 0.5),
            AnchorPoint.Center => Center,
            AnchorPoint.MiddleRight => new(MaxX, MinY + Height * 0.5),
            AnchorPoint.TopLeft => new(MinX, MaxY),
            AnchorPoint.TopCenter => new(MinX + Width * 0.5, MaxY),
            AnchorPoint.TopRight => new(MaxX, MaxY),
            _ => Center
        };
    }
}

/// <summary>
/// 2x3 affine transformation matrix in Y-up millimeter world space:
/// x' = M11 * x + M12 * y + Tx
/// y' = M21 * x + M22 * y + Ty
/// </summary>
public readonly record struct Matrix2D(double M11, double M12, double M21, double M22, double Tx, double Ty)
{
    public static Matrix2D Identity => new(1, 0, 0, 1, 0, 0);

    public static Matrix2D CreateTranslation(double dx, double dy) => new(1, 0, 0, 1, dx, dy);

    public static Matrix2D CreateScale(double sx, double sy) => new(sx, 0, 0, sy, 0, 0);

    public static Matrix2D CreateScale(double sx, double sy, double cx, double cy)
    {
        return new Matrix2D(sx, 0, 0, sy, cx - sx * cx, cy - sy * cy);
    }

    public static Matrix2D CreateRotationDegrees(double angleDeg)
    {
        double rad = angleDeg * Math.PI / 180.0;
        double c = Math.Cos(rad);
        double s = Math.Sin(rad);
        return new Matrix2D(c, -s, s, c, 0, 0);
    }

    public static Matrix2D CreateRotationDegrees(double angleDeg, double cx, double cy)
    {
        double rad = angleDeg * Math.PI / 180.0;
        double c = Math.Cos(rad);
        double s = Math.Sin(rad);
        double tx = cx - c * cx + s * cy;
        double ty = cy - s * cx - c * cy;
        return new Matrix2D(c, -s, s, c, tx, ty);
    }

    public static Matrix2D CreateSkewXDegrees(double angleDeg)
    {
        double t = Math.Tan(angleDeg * Math.PI / 180.0);
        return new Matrix2D(1, t, 0, 1, 0, 0);
    }

    public static Matrix2D CreateSkewYDegrees(double angleDeg)
    {
        double t = Math.Tan(angleDeg * Math.PI / 180.0);
        return new Matrix2D(1, 0, t, 1, 0, 0);
    }

    /// <summary>
    /// Matrix multiplication where 'left' is applied AFTER 'right': (left * right)(p) = left(right(p)).
    /// </summary>
    public static Matrix2D Multiply(Matrix2D left, Matrix2D right)
    {
        return new Matrix2D(
            left.M11 * right.M11 + left.M12 * right.M21,
            left.M11 * right.M12 + left.M12 * right.M22,
            left.M21 * right.M11 + left.M22 * right.M21,
            left.M21 * right.M12 + left.M22 * right.M22,
            left.M11 * right.Tx + left.M12 * right.Ty + left.Tx,
            left.M21 * right.Tx + left.M22 * right.Ty + left.Ty
        );
    }

    public Point2D TransformPoint(Point2D p)
    {
        return new Point2D(
            M11 * p.X + M12 * p.Y + Tx,
            M21 * p.X + M22 * p.Y + Ty);
    }

    public Rect2D TransformBounds(Rect2D rect)
    {
        if (rect.IsEmpty) return Rect2D.Empty;
        if (this == Identity) return rect;

        var p0 = TransformPoint(new Point2D(rect.MinX, rect.MinY));
        var p1 = TransformPoint(new Point2D(rect.MaxX, rect.MinY));
        var p2 = TransformPoint(new Point2D(rect.MaxX, rect.MaxY));
        var p3 = TransformPoint(new Point2D(rect.MinX, rect.MaxY));

        double minX = Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X));
        double minY = Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y));
        double maxX = Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X));
        double maxY = Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y));
        return Rect2D.FromMinMax(minX, minY, maxX, maxY);
    }

    public bool TryInvert(out Matrix2D inverse)
    {
        double det = M11 * M22 - M12 * M21;
        if (Math.Abs(det) < 1e-12)
        {
            inverse = Identity;
            return false;
        }

        double invDet = 1.0 / det;
        double n11 = M22 * invDet;
        double n12 = -M12 * invDet;
        double n21 = -M21 * invDet;
        double n22 = M11 * invDet;
        double ntx = -(n11 * Tx + n12 * Ty);
        double nty = -(n21 * Tx + n22 * Ty);
        inverse = new Matrix2D(n11, n12, n21, n22, ntx, nty);
        return true;
    }

    public double GetRotationDegrees()
    {
        return Math.Atan2(M21, M11) * 180.0 / Math.PI;
    }

    public (double ScaleX, double ScaleY) GetScaleFactors()
    {
        double sx = Math.Sqrt(M11 * M11 + M21 * M21);
        double sy = Math.Sqrt(M12 * M12 + M22 * M22);
        double det = M11 * M22 - M12 * M21;
        if (det < 0) sy = -sy;
        return (sx, sy);
    }

    public bool IsAxisAlignedNoRotation(double eps = 1e-6)
    {
        return Math.Abs(M12) < eps && Math.Abs(M21) < eps;
    }
}

public sealed class Polyline2D
{
    private static readonly ReadOnlyCollection<Point2D> EmptyPoints = Array.AsReadOnly(Array.Empty<Point2D>());

    private Point2D[]? _points = Array.Empty<Point2D>();
    private ReadOnlyCollection<Point2D>? _pointsView = EmptyPoints;

    public IReadOnlyList<Point2D> Points
    {
        get => _pointsView!;
        init
        {
            if (value is null)
            {
                _points = null;
                _pointsView = null;
                return;
            }

            var copy = value.ToArray();
            _points = copy;
            _pointsView = copy.Length == 0 ? EmptyPoints : Array.AsReadOnly(copy);
        }
    }

    public bool IsClosed { get; init; }

    public Polyline2D() { }

    public Polyline2D(IEnumerable<Point2D> points, bool isClosed)
    {
        ArgumentNullException.ThrowIfNull(points);
        var copy = points.ToArray();
        _points = copy;
        _pointsView = copy.Length == 0 ? EmptyPoints : Array.AsReadOnly(copy);
        IsClosed = isClosed;
    }

    internal Polyline2D(Point2D[] points, bool isClosed, bool takeOwnership)
    {
        ArgumentNullException.ThrowIfNull(points);
        var buffer = takeOwnership ? points : (Point2D[])points.Clone();
        _points = buffer;
        _pointsView = buffer.Length == 0 ? EmptyPoints : Array.AsReadOnly(buffer);
        IsClosed = isClosed;
    }

    internal Polyline2D(List<Point2D> points, bool isClosed, bool takeOwnership)
    {
        ArgumentNullException.ThrowIfNull(points);
        var buffer = points.ToArray();
        _points = buffer;
        _pointsView = buffer.Length == 0 ? EmptyPoints : Array.AsReadOnly(buffer);
        IsClosed = isClosed;
    }

    public Polyline2D Transform(Matrix2D m)
    {
        var src = _points ?? Array.Empty<Point2D>();
        if (src.Length == 0)
        {
            return new Polyline2D(Array.Empty<Point2D>(), IsClosed, takeOwnership: true);
        }

        var pts = new Point2D[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            pts[i] = m.TransformPoint(src[i]);
        }
        return new Polyline2D(pts, IsClosed, takeOwnership: true);
    }

    public Polyline2D Reverse()
    {
        var src = _points;
        if (src is null || src.Length <= 1)
        {
            return this;
        }

        var reversed = new Point2D[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            reversed[i] = src[src.Length - 1 - i];
        }
        return new Polyline2D(reversed, IsClosed, takeOwnership: true);
    }

    public Polyline2D Clone() => this;

    public Rect2D GetBounds()
    {
        var src = _points;
        if (src is null || src.Length == 0) return Rect2D.Empty;
        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;
        for (int i = 0; i < src.Length; i++)
        {
            var p = src[i];
            if (p.X < minX) minX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.X > maxX) maxX = p.X;
            if (p.Y > maxY) maxY = p.Y;
        }
        return Rect2D.FromMinMax(minX, minY, maxX, maxY);
    }

    public Rect2D GetTransformedBounds(Matrix2D m)
    {
        if (m == Matrix2D.Identity)
        {
            return GetBounds();
        }

        var src = _points;
        if (src is null || src.Length == 0) return Rect2D.Empty;
        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;
        for (int i = 0; i < src.Length; i++)
        {
            var p = src[i];
            double tx = m.M11 * p.X + m.M12 * p.Y + m.Tx;
            double ty = m.M21 * p.X + m.M22 * p.Y + m.Ty;
            if (tx < minX) minX = tx;
            if (ty < minY) minY = ty;
            if (tx > maxX) maxX = tx;
            if (ty > maxY) maxY = ty;
        }
        return Rect2D.FromMinMax(minX, minY, maxX, maxY);
    }

    public double Length()
    {
        var src = _points;
        if (src is null || src.Length < 2) return 0;
        double sum = 0;
        for (int i = 1; i < src.Length; i++)
        {
            sum += src[i - 1].DistanceTo(src[i]);
        }
        if (IsClosed && src.Length > 2)
        {
            sum += src[^1].DistanceTo(src[0]);
        }
        return sum;
    }

    public double SignedArea()
    {
        var src = _points;
        if (!IsClosed || src is null || src.Length < 3) return 0;
        double area = 0;
        for (int i = 0; i < src.Length; i++)
        {
            var a = src[i];
            var b = src[(i + 1) % src.Length];
            area += (a.X * b.Y - b.X * a.Y);
        }
        return area * 0.5;
    }
}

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

    private static double PointToLineDistance(Point2D p, Point2D a, Point2D b)
    {
        double dx = b.X - a.X;
        double dy = b.Y - a.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-9) return p.DistanceTo(a);
        return Math.Abs((p.X - a.X) * dy - (p.Y - a.Y) * dx) / len;
    }

    /// <summary>
    /// Joins open polylines whose endpoints are within toleranceMm into continuous or closed polylines.
    /// Closed polylines pass through unchanged.
    /// </summary>
    public static List<Polyline2D> AutoJoinOpenPolylines(IEnumerable<Polyline2D> input, double toleranceMm = 0.01)
    {
        var result = new List<Polyline2D>();
        var open = new List<List<Point2D>>();

        foreach (var poly in input)
        {
            if (poly.Points.Count < 2) continue;
            if (poly.IsClosed)
            {
                result.Add(poly.Clone());
            }
            else
            {
                open.Add(new List<Point2D>(poly.Points));
            }
        }

        double tolSq = toleranceMm * toleranceMm;

        while (open.Count > 0)
        {
            var chain = open[0];
            open.RemoveAt(0);

            bool merged = true;
            while (merged)
            {
                merged = false;
                for (int i = 0; i < open.Count; i++)
                {
                    var cand = open[i];
                    var chainStart = chain[0];
                    var chainEnd = chain[^1];
                    var candStart = cand[0];
                    var candEnd = cand[^1];

                    if (chainEnd.DistanceSquaredTo(candStart) <= tolSq)
                    {
                        chain.AddRange(cand.Skip(1));
                        open.RemoveAt(i);
                        merged = true;
                        break;
                    }
                    if (chainEnd.DistanceSquaredTo(candEnd) <= tolSq)
                    {
                        cand.Reverse();
                        chain.AddRange(cand.Skip(1));
                        open.RemoveAt(i);
                        merged = true;
                        break;
                    }
                    if (chainStart.DistanceSquaredTo(candEnd) <= tolSq)
                    {
                        chain.InsertRange(0, cand.Take(cand.Count - 1));
                        open.RemoveAt(i);
                        merged = true;
                        break;
                    }
                    if (chainStart.DistanceSquaredTo(candStart) <= tolSq)
                    {
                        cand.Reverse();
                        chain.InsertRange(0, cand.Take(cand.Count - 1));
                        open.RemoveAt(i);
                        merged = true;
                        break;
                    }
                }
            }

            bool isClosed = chain.Count >= 3 && chain[0].DistanceSquaredTo(chain[^1]) <= tolSq;
            if (isClosed)
            {
                chain.RemoveAt(chain.Count - 1);
            }

            if (chain.Count >= (isClosed ? 3 : 2))
            {
                result.Add(new Polyline2D(chain, isClosed));
            }
        }

        return result;
    }
}
