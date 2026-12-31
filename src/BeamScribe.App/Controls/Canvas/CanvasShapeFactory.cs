using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Controls;

internal static class CanvasShapeFactory
{
    public static ShapeItem? CreateDrawnShape(
        CanvasTool tool,
        Guid activeLayerId,
        Point2D p0,
        Point2D p1,
        bool constrainSquare)
    {
        if (p0.DistanceTo(p1) < 0.5) return null;

        double minX = Math.Min(p0.X, p1.X);
        double minY = Math.Min(p0.Y, p1.Y);
        double w = Math.Max(0.5, Math.Abs(p1.X - p0.X));
        double h = Math.Max(0.5, Math.Abs(p1.Y - p0.Y));

        if (constrainSquare &&
            tool is CanvasTool.Rectangle or CanvasTool.RoundedRectangle or CanvasTool.Ellipse)
        {
            double side = Math.Max(w, h);
            w = side;
            h = side;
            if (p1.X < p0.X) minX = p0.X - side;
            if (p1.Y < p0.Y) minY = p0.Y - side;
        }

        return tool switch
        {
            CanvasTool.Line => new LineShape
            {
                LayerId = activeLayerId,
                X1 = 0,
                Y1 = 0,
                X2 = p1.X - p0.X,
                Y2 = p1.Y - p0.Y,
                Transform = Matrix2D.CreateTranslation(p0.X, p0.Y)
            },
            CanvasTool.Rectangle => new RectangleShape
            {
                LayerId = activeLayerId,
                LocalWidth = w,
                LocalHeight = h,
                CornerRadius = 0,
                Transform = Matrix2D.CreateTranslation(minX, minY)
            },
            CanvasTool.RoundedRectangle => new RectangleShape
            {
                Name = "Rounded Rectangle",
                LayerId = activeLayerId,
                LocalWidth = w,
                LocalHeight = h,
                CornerRadius = Math.Round(Math.Min(w, h) * 0.15, 2),
                Transform = Matrix2D.CreateTranslation(minX, minY)
            },
            CanvasTool.Ellipse => new EllipseShape
            {
                Name = w == h ? "Circle" : "Ellipse",
                LayerId = activeLayerId,
                LocalWidth = w,
                LocalHeight = h,
                Transform = Matrix2D.CreateTranslation(minX, minY)
            },
            _ => null
        };
    }
}
