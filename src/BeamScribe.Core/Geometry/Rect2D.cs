namespace BeamScribe.Core.Geometry;

public readonly record struct Rect2D(double X, double Y, double Width, double Height)
{
    public static Rect2D Empty => new(0, 0, -1, -1);

    public bool IsEmpty => Width < 0 || Height < 0;
    public double MinX => X;
    public double MinY => Y;
    public double MaxX => X + Width;
    public double MaxY => Y + Height;
    public Point2D Center => new(X + Width * 0.5, Y + Height * 0.5);

    public static Rect2D FromMinMax(double minX, double minY, double maxX, double maxY) =>
        new(minX, minY, Math.Max(0, maxX - minX), Math.Max(0, maxY - minY));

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

    public Point2D GetAnchorPoint(AnchorPoint anchor) => anchor switch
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
