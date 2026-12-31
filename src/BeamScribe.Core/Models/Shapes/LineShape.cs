using BeamScribe.Core.Geometry;

namespace BeamScribe.Core.Models;

public sealed class LineShape : ShapeItem
{
    public double X1
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateCache();
        }
    }

    public double Y1
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateCache();
        }
    }

    public double X2
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateCache();
        }
    }

    public double Y2
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateCache();
        }
    }

    protected override bool LocalGeometryDependsOnTolerance => false;

    public LineShape() => Name = "Line";

    public override List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05)
    {
        Point2D[] pts = [new(X1, Y1), new(X2, Y2)];
        return [new(pts, isClosed: false, takeOwnership: true)];
    }

    public override ShapeItem CloneWithNewIds(bool preserveIds = false)
    {
        var clone = new LineShape
        {
            X1 = X1,
            Y1 = Y1,
            X2 = X2,
            Y2 = Y2
        };
        CopyBasePropertiesTo(clone, preserveIds);
        clone.CopyCacheFrom(this);
        return clone;
    }
}
