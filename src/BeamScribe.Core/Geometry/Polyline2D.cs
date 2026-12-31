using System.Collections.ObjectModel;

namespace BeamScribe.Core.Geometry;

public sealed class Polyline2D
{
    private static readonly ReadOnlyCollection<Point2D> EmptyPoints = Array.AsReadOnly<Point2D>([]);

    private Point2D[]? _points = [];
    private ReadOnlyCollection<Point2D>? _pointsView = EmptyPoints;

    public IReadOnlyList<Point2D> Points
    {
        get => _pointsView!;
        init
        {
            // Preserve null so LaserDocumentValidator can reject malformed JSON {"Points": null}.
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
        var src = _points ?? [];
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
}
