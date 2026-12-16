using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using BeamScribe.Core.Geometry;
using SkiaSharp;

namespace BeamScribe.Core.Models;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(LineShape), "line")]
[JsonDerivedType(typeof(RectangleShape), "rect")]
[JsonDerivedType(typeof(EllipseShape), "ellipse")]
[JsonDerivedType(typeof(PathShape), "path")]
[JsonDerivedType(typeof(TextShape), "text")]
[JsonDerivedType(typeof(GroupShape), "group")]
public abstract class ShapeItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public Guid LayerId { get; set; }
    public Matrix2D Transform { get; set; } = Matrix2D.Identity;
    public bool IsVisible { get; set; } = true;
    public bool IsLocked { get; set; }

    public abstract List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05);

    public virtual List<Polyline2D> GetWorldPolylines(double toleranceMm = 0.05)
    {
        var local = GetLocalPolylines(toleranceMm);
        var result = new List<Polyline2D>(local.Count);
        foreach (var poly in local)
        {
            result.Add(poly.Transform(Transform));
        }
        return result;
    }

    public virtual Rect2D GetWorldBounds(double toleranceMm = 0.05)
    {
        var bounds = Rect2D.Empty;
        foreach (var poly in GetWorldPolylines(toleranceMm))
        {
            bounds = bounds.Union(poly.GetBounds());
        }
        return bounds;
    }

    public virtual bool HitTest(Point2D worldPoint, double toleranceMm = 2.0)
    {
        var bounds = GetWorldBounds();
        if (bounds.IsEmpty || !bounds.Inflate(toleranceMm).Contains(worldPoint))
        {
            return false;
        }

        foreach (var poly in GetWorldPolylines())
        {
            var pts = poly.Points;
            if (pts.Count < 2) continue;

            for (int i = 1; i < pts.Count; i++)
            {
                if (PathFlattener.PointToSegmentDistance(worldPoint, pts[i - 1], pts[i]) <= toleranceMm)
                    return true;
            }
            if (poly.IsClosed && pts.Count > 2)
            {
                if (PathFlattener.PointToSegmentDistance(worldPoint, pts[^1], pts[0]) <= toleranceMm)
                    return true;
                if (IsPointInPolygon(worldPoint, pts))
                    return true;
            }
        }
        return false;
    }

    protected static bool IsPointInPolygon(Point2D p, List<Point2D> poly)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var pi = poly[i];
            var pj = poly[j];
            bool intersect = ((pi.Y > p.Y) != (pj.Y > p.Y)) &&
                             (p.X < (pj.X - pi.X) * (p.Y - pi.Y) / ((pj.Y - pi.Y) + 1e-15) + pi.X);
            if (intersect) inside = !inside;
        }
        return inside;
    }

    public virtual IEnumerable<ShapeItem> EnumerateLeafShapes()
    {
        yield return this;
    }

    public virtual void TranslateWorld(double dx, double dy)
    {
        Transform = Matrix2D.Multiply(Matrix2D.CreateTranslation(dx, dy), Transform);
    }

    public virtual void RotateAroundCenter(double deltaDeg)
    {
        var bounds = GetWorldBounds();
        if (bounds.IsEmpty) return;
        var center = bounds.Center;
        Transform = Matrix2D.Multiply(Matrix2D.CreateRotationDegrees(deltaDeg, center.X, center.Y), Transform);
    }

    public virtual void ScaleAroundAnchor(AnchorPoint anchor, double newWidth, double newHeight)
    {
        var bounds = GetWorldBounds();
        if (bounds.IsEmpty) return;

        var anchorPt = bounds.GetAnchorPoint(anchor);
        double curW = Math.Max(bounds.Width, 1e-4);
        double curH = Math.Max(bounds.Height, 1e-4);
        double sx = newWidth / curW;
        double sy = newHeight / curH;

        Transform = Matrix2D.Multiply(Matrix2D.CreateScale(sx, sy, anchorPt.X, anchorPt.Y), Transform);
    }

    public void FlipHorizontal(double centerX)
    {
        Transform = Matrix2D.Multiply(Matrix2D.CreateScale(-1, 1, centerX, 0), Transform);
    }

    public void FlipVertical(double centerY)
    {
        Transform = Matrix2D.Multiply(Matrix2D.CreateScale(1, -1, 0, centerY), Transform);
    }

    protected static double GetAnchorRatioX(AnchorPoint anchor) => anchor switch
    {
        AnchorPoint.BottomLeft or AnchorPoint.MiddleLeft or AnchorPoint.TopLeft => 0.0,
        AnchorPoint.BottomCenter or AnchorPoint.Center or AnchorPoint.TopCenter => 0.5,
        _ => 1.0
    };

    protected static double GetAnchorRatioY(AnchorPoint anchor) => anchor switch
    {
        AnchorPoint.BottomLeft or AnchorPoint.BottomCenter or AnchorPoint.BottomRight => 0.0,
        AnchorPoint.MiddleLeft or AnchorPoint.Center or AnchorPoint.MiddleRight => 0.5,
        _ => 1.0
    };

    public abstract ShapeItem CloneWithNewIds(bool preserveIds = false);
}

public sealed class LineShape : ShapeItem
{
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }

    public LineShape() { Name = "Line"; }

    public override List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05)
    {
        return new List<Polyline2D>
        {
            new(new[] { new Point2D(X1, Y1), new Point2D(X2, Y2) }, isClosed: false)
        };
    }

    public override ShapeItem CloneWithNewIds(bool preserveIds = false) => new LineShape
    {
        Id = preserveIds ? Id : Guid.NewGuid(),
        Name = Name,
        LayerId = LayerId,
        Transform = Transform,
        IsVisible = IsVisible,
        IsLocked = IsLocked,
        X1 = X1,
        Y1 = Y1,
        X2 = X2,
        Y2 = Y2
    };
}

public sealed class RectangleShape : ShapeItem
{
    public double LocalWidth { get; set; } = 50;
    public double LocalHeight { get; set; } = 30;
    public double CornerRadius { get; set; }

    public RectangleShape() { Name = "Rectangle"; }

    public override void ScaleAroundAnchor(AnchorPoint anchor, double newWidth, double newHeight)
    {
        if (!Transform.IsAxisAlignedNoRotation())
        {
            base.ScaleAroundAnchor(anchor, newWidth, newHeight);
            return;
        }

        var bounds = GetWorldBounds();
        if (bounds.IsEmpty) return;
        var anchorPt = bounds.GetAnchorPoint(anchor);

        var (curSx, curSy) = Transform.GetScaleFactors();
        double signedSx = curSx < 0 ? -1 : 1;
        double signedSy = curSy < 0 ? -1 : 1;
        double w = Math.Max(0.01, newWidth);
        double h = Math.Max(0.01, newHeight);

        double newLeft = anchorPt.X - GetAnchorRatioX(anchor) * w;
        double newBottom = anchorPt.Y - GetAnchorRatioY(anchor) * h;

        LocalWidth = w;
        LocalHeight = h;
        CornerRadius = Math.Min(CornerRadius, Math.Min(w, h) * 0.5);
        double tx = signedSx < 0 ? newLeft + w : newLeft;
        double ty = signedSy < 0 ? newBottom + h : newBottom;
        Transform = new Matrix2D(signedSx, 0, 0, signedSy, tx, ty);
    }

    public override List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05)
    {
        double w = Math.Max(0.01, LocalWidth);
        double h = Math.Max(0.01, LocalHeight);
        double r = Math.Clamp(CornerRadius, 0, Math.Min(w, h) * 0.5);

        if (r <= 1e-4)
        {
            return new List<Polyline2D>
            {
                new(new[]
                {
                    new Point2D(0, 0),
                    new Point2D(w, 0),
                    new Point2D(w, h),
                    new Point2D(0, h)
                }, isClosed: true)
            };
        }

        var builder = new SKPathBuilder();
        builder.AddRoundRect(new SKRect(0, 0, (float)w, (float)h), (float)r, (float)r);
        using var path = builder.Detach();
        return PathFlattener.FlattenSKPath(path, toleranceMm);
    }

    public override ShapeItem CloneWithNewIds(bool preserveIds = false) => new RectangleShape
    {
        Id = preserveIds ? Id : Guid.NewGuid(),
        Name = Name,
        LayerId = LayerId,
        Transform = Transform,
        IsVisible = IsVisible,
        IsLocked = IsLocked,
        LocalWidth = LocalWidth,
        LocalHeight = LocalHeight,
        CornerRadius = CornerRadius
    };
}

public sealed class EllipseShape : ShapeItem
{
    public double LocalWidth { get; set; } = 40;
    public double LocalHeight { get; set; } = 40;

    public EllipseShape() { Name = "Ellipse"; }

    public override void ScaleAroundAnchor(AnchorPoint anchor, double newWidth, double newHeight)
    {
        if (!Transform.IsAxisAlignedNoRotation())
        {
            base.ScaleAroundAnchor(anchor, newWidth, newHeight);
            return;
        }

        var bounds = GetWorldBounds();
        if (bounds.IsEmpty) return;
        var anchorPt = bounds.GetAnchorPoint(anchor);

        var (curSx, curSy) = Transform.GetScaleFactors();
        double signedSx = curSx < 0 ? -1 : 1;
        double signedSy = curSy < 0 ? -1 : 1;
        double w = Math.Max(0.01, newWidth);
        double h = Math.Max(0.01, newHeight);
        double newLeft = anchorPt.X - GetAnchorRatioX(anchor) * w;
        double newBottom = anchorPt.Y - GetAnchorRatioY(anchor) * h;

        LocalWidth = w;
        LocalHeight = h;
        double tx = signedSx < 0 ? newLeft + w : newLeft;
        double ty = signedSy < 0 ? newBottom + h : newBottom;
        Transform = new Matrix2D(signedSx, 0, 0, signedSy, tx, ty);
    }

    public override List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05)
    {
        double rx = Math.Max(0.01, LocalWidth * 0.5);
        double ry = Math.Max(0.01, LocalHeight * 0.5);
        double maxR = Math.Max(rx, ry);
        // Segment count based on sagitta error <= toleranceMm
        double cosArg = Math.Clamp(1.0 - toleranceMm / maxR, -1.0, 1.0);
        double dTheta = 2.0 * Math.Acos(cosArg);
        int steps = dTheta > 1e-4 ? Math.Clamp((int)Math.Ceiling(2.0 * Math.PI / dTheta), 16, 720) : 64;

        var pts = new List<Point2D>(steps);
        for (int i = 0; i < steps; i++)
        {
            double angle = 2.0 * Math.PI * i / steps;
            pts.Add(new Point2D(rx + rx * Math.Cos(angle), ry + ry * Math.Sin(angle)));
        }
        return new List<Polyline2D> { new(pts, isClosed: true) };
    }

    public override ShapeItem CloneWithNewIds(bool preserveIds = false) => new EllipseShape
    {
        Id = preserveIds ? Id : Guid.NewGuid(),
        Name = Name,
        LayerId = LayerId,
        Transform = Transform,
        IsVisible = IsVisible,
        IsLocked = IsLocked,
        LocalWidth = LocalWidth,
        LocalHeight = LocalHeight
    };
}

public sealed class PathShape : ShapeItem
{
    public List<Polyline2D> SubPaths { get; set; } = new();

    public PathShape() { Name = "Path"; }

    public override List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05)
    {
        return SubPaths.Select(p => p.Clone()).ToList();
    }

    public override ShapeItem CloneWithNewIds(bool preserveIds = false) => new PathShape
    {
        Id = preserveIds ? Id : Guid.NewGuid(),
        Name = Name,
        LayerId = LayerId,
        Transform = Transform,
        IsVisible = IsVisible,
        IsLocked = IsLocked,
        SubPaths = SubPaths.Select(p => p.Clone()).ToList()
    };
}

public sealed class TextShape : ShapeItem
{
    private (string Text, string FontFamily, double FontSizeMm, bool IsBold, bool IsItalic, double Tol)? _cacheKey;
    private List<Polyline2D>? _cachedLocalPolylines;

    public string Text { get; set; } = "Text";
    public string FontFamily { get; set; } = "Arial";
    public double FontSizeMm { get; set; } = 20;
    public bool IsBold { get; set; }
    public bool IsItalic { get; set; }

    public TextShape() { Name = "Text"; }

    public override List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05)
    {
        if (string.IsNullOrEmpty(Text)) return new List<Polyline2D>();

        var key = (Text, FontFamily, FontSizeMm, IsBold, IsItalic, toleranceMm);
        if (_cachedLocalPolylines != null && _cacheKey == key)
        {
            return _cachedLocalPolylines.Select(p => p.Clone()).ToList();
        }

        var slant = IsItalic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright;
        var weight = IsBold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal;
        using var typeface = SKTypeface.FromFamilyName(FontFamily, weight, SKFontStyleWidth.Normal, slant)
                             ?? SKTypeface.Default;
        using var font = new SKFont(typeface, (float)Math.Max(1.0, FontSizeMm));
        using var path = font.GetTextPath(Text, SKPoint.Empty);
        if (path == null || path.IsEmpty) return new List<Polyline2D>();

        var raw = PathFlattener.FlattenSKPath(path, toleranceMm);
        if (raw.Count == 0) return raw;

        // Skia text path has Y pointing down (negative Y above baseline).
        // Flip Y around Y=0 and shift so local bounds start at (0, 0).
        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        foreach (var poly in raw)
        {
            foreach (var p in poly.Points)
            {
                double flippedY = -p.Y;
                if (p.X < minX) minX = p.X;
                if (flippedY < minY) minY = flippedY;
            }
        }

        if (double.IsInfinity(minX)) return new List<Polyline2D>();

        var flipped = new List<Polyline2D>(raw.Count);
        foreach (var poly in raw)
        {
            var pts = new List<Point2D>(poly.Points.Count);
            foreach (var p in poly.Points)
            {
                pts.Add(new Point2D(p.X - minX, -p.Y - minY));
            }
            flipped.Add(new Polyline2D(pts, poly.IsClosed));
        }

        _cacheKey = key;
        _cachedLocalPolylines = flipped;
        return flipped.Select(p => p.Clone()).ToList();
    }

    public override ShapeItem CloneWithNewIds(bool preserveIds = false) => new TextShape
    {
        Id = preserveIds ? Id : Guid.NewGuid(),
        Name = Name,
        LayerId = LayerId,
        Transform = Transform,
        IsVisible = IsVisible,
        IsLocked = IsLocked,
        Text = Text,
        FontFamily = FontFamily,
        FontSizeMm = FontSizeMm,
        IsBold = IsBold,
        IsItalic = IsItalic
    };
}

public sealed class GroupShape : ShapeItem
{
    public List<ShapeItem> Children { get; set; } = new();

    public GroupShape() { Name = "Group"; }

    public override List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05)
    {
        var result = new List<Polyline2D>();
        foreach (var child in Children)
        {
            if (!child.IsVisible) continue;
            foreach (var poly in child.GetWorldPolylines(toleranceMm))
            {
                result.Add(poly);
            }
        }
        return result;
    }

    public override IEnumerable<ShapeItem> EnumerateLeafShapes()
    {
        foreach (var child in Children)
        {
            if (!child.IsVisible) continue;
            foreach (var leaf in child.EnumerateLeafShapes())
            {
                // Return clones with group transform baked into world transform for geometry/export queries
                var baked = leaf.CloneWithNewIds(preserveIds: true);
                baked.Transform = Matrix2D.Multiply(Transform, leaf.Transform);
                yield return baked;
            }
        }
    }

    public List<ShapeItem> Ungroup()
    {
        var ungrouped = new List<ShapeItem>(Children.Count);
        foreach (var child in Children)
        {
            var copy = child.CloneWithNewIds(preserveIds: true);
            copy.Transform = Matrix2D.Multiply(Transform, child.Transform);
            ungrouped.Add(copy);
        }
        return ungrouped;
    }

    public override ShapeItem CloneWithNewIds(bool preserveIds = false) => new GroupShape
    {
        Id = preserveIds ? Id : Guid.NewGuid(),
        Name = Name,
        LayerId = LayerId,
        Transform = Transform,
        IsVisible = IsVisible,
        IsLocked = IsLocked,
        Children = Children.Select(c => c.CloneWithNewIds(preserveIds)).ToList()
    };
}
