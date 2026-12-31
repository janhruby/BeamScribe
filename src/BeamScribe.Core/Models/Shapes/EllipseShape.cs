using BeamScribe.Core.Geometry;

namespace BeamScribe.Core.Models;

public sealed class EllipseShape : SizedShape
{
    public EllipseShape() : base(40, 40) => Name = "Ellipse";

    public override List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05)
    {
        double rx = Math.Max(0.01, LocalWidth * 0.5);
        double ry = Math.Max(0.01, LocalHeight * 0.5);
        double maxR = Math.Max(rx, ry);
        // Segment count based on sagitta error <= toleranceMm
        double cosArg = Math.Clamp(1.0 - toleranceMm / maxR, -1.0, 1.0);
        double dTheta = 2.0 * Math.Acos(cosArg);
        int steps = dTheta > 1e-4 ? Math.Clamp((int)Math.Ceiling(2.0 * Math.PI / dTheta), 16, 720) : 64;

        var pts = new Point2D[steps];
        for (int i = 0; i < steps; i++)
        {
            double angle = 2.0 * Math.PI * i / steps;
            pts[i] = new Point2D(rx + rx * Math.Cos(angle), ry + ry * Math.Sin(angle));
        }

        return [new(pts, isClosed: true, takeOwnership: true)];
    }

    public override ShapeItem CloneWithNewIds(bool preserveIds = false)
    {
        var clone = new EllipseShape();
        CopySizedPropertiesTo(clone, preserveIds);
        clone.CopyCacheFrom(this);
        return clone;
    }
}
