using BeamScribe.Core.Geometry;
using SkiaSharp;

namespace BeamScribe.Core.Models;

public sealed class RectangleShape : SizedShape
{
    public double CornerRadius
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateCache();
        }
    }

    protected override bool LocalGeometryDependsOnTolerance => CornerRadius > 1e-4;

    public RectangleShape() : base(50, 30) => Name = "Rectangle";

    protected override void OnLocalSizeChanged()
        => CornerRadius = Math.Min(CornerRadius, Math.Min(LocalWidth, LocalHeight) * 0.5);

    public override List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05)
    {
        double w = Math.Max(0.01, LocalWidth);
        double h = Math.Max(0.01, LocalHeight);
        double r = Math.Clamp(CornerRadius, 0, Math.Min(w, h) * 0.5);

        if (r <= 1e-4)
        {
            Point2D[] pts = [new(0, 0), new(w, 0), new(w, h), new(0, h)];
            return [new(pts, isClosed: true, takeOwnership: true)];
        }

        var builder = new SKPathBuilder();
        builder.AddRoundRect(new SKRect(0, 0, (float)w, (float)h), (float)r, (float)r);
        using var path = builder.Detach();
        return PathFlattener.FlattenSKPath(path, toleranceMm);
    }

    public override ShapeItem CloneWithNewIds(bool preserveIds = false)
    {
        var clone = new RectangleShape { CornerRadius = CornerRadius };
        CopySizedPropertiesTo(clone, preserveIds);
        clone.CopyCacheFrom(this);
        return clone;
    }
}
