using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using BeamScribe.Core.Geometry;
using SkiaSharp;

namespace BeamScribe.Core.Models;

internal struct ToleranceCache<T> where T : class
{
    private double _primaryTol;
    private T? _primaryEntry;
    private Dictionary<double, T>? _overflow;

    public readonly bool TryGetValue(double tolerance, [NotNullWhen(true)] out T? entry)
    {
        var primary = _primaryEntry;
        if (primary != null && _primaryTol == tolerance)
        {
            entry = primary;
            return true;
        }

        var overflow = _overflow;
        if (overflow != null && overflow.TryGetValue(tolerance, out entry))
        {
            return true;
        }

        entry = null;
        return false;
    }

    public void Set(double tolerance, T entry)
    {
        if (_primaryEntry == null || _primaryTol == tolerance)
        {
            _primaryTol = tolerance;
            _primaryEntry = entry;
            return;
        }

        _overflow ??= new Dictionary<double, T>(2);
        _overflow[tolerance] = entry;
    }

    public void Clear()
    {
        _primaryTol = double.NaN;
        _primaryEntry = null;
        _overflow = null;
    }

    public readonly ToleranceCache<T> Clone() => new()
    {
        _primaryTol = _primaryTol,
        _primaryEntry = _primaryEntry,
        _overflow = _overflow is { Count: > 0 } overflow
            ? new Dictionary<double, T>(overflow)
            : null
    };
}

internal static class ToleranceCacheExtensions
{
    public static T GetOrCreate<T>(ref this ToleranceCache<T> cache, double tolerance) where T : class, new()
    {
        if (cache.TryGetValue(tolerance, out var existing))
        {
            return existing;
        }

        var created = new T();
        cache.Set(tolerance, created);
        return created;
    }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(LineShape), "line")]
[JsonDerivedType(typeof(RectangleShape), "rect")]
[JsonDerivedType(typeof(EllipseShape), "ellipse")]
[JsonDerivedType(typeof(PathShape), "path")]
[JsonDerivedType(typeof(TextShape), "text")]
[JsonDerivedType(typeof(GroupShape), "group")]
public abstract class ShapeItem
{
    protected static readonly ReadOnlyCollection<Polyline2D> EmptyPolylines = Array.AsReadOnly(Array.Empty<Polyline2D>());

    private sealed class CachedWorldGeometry
    {
        public Matrix2D WorldTransform { get; }
        public long Stamp { get; }
        public ReadOnlyCollection<Polyline2D>? Polylines { get; }
        public Rect2D Bounds { get; }

        public CachedWorldGeometry(
            Matrix2D worldTransform,
            long stamp,
            ReadOnlyCollection<Polyline2D>? polylines,
            Rect2D bounds)
        {
            WorldTransform = worldTransform;
            Stamp = stamp;
            Polylines = polylines;
            Bounds = bounds;
        }
    }

    private Matrix2D _transform = Matrix2D.Identity;
    private bool _isVisible = true;
    private long _geometryVersion;
    private ToleranceCache<CachedWorldGeometry> _worldCache;

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public Guid LayerId { get; set; }
    internal ShapeItem? Parent { get; set; }

    public Matrix2D Transform
    {
        get => _transform;
        set
        {
            if (_transform == value) return;
            _transform = value;
            InvalidateCache();
        }
    }

    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (_isVisible == value) return;
            _isVisible = value;
            InvalidateCache();
        }
    }

    public bool IsLocked { get; set; }

    protected virtual bool LocalGeometryDependsOnTolerance => true;

    internal virtual long GetGeometryStamp() => _geometryVersion;

    public void InvalidateCache()
    {
        _geometryVersion++;
        _worldCache.Clear();
        OnCacheInvalidated();
        Parent?.InvalidateCache();
    }

    protected virtual void OnCacheInvalidated() { }

    internal static Matrix2D CombineTransforms(Matrix2D parentTransform, Matrix2D childTransform)
    {
        if (parentTransform == Matrix2D.Identity) return childTransform;
        if (childTransform == Matrix2D.Identity) return parentTransform;
        return Matrix2D.Multiply(parentTransform, childTransform);
    }

    public abstract List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05);

    protected virtual IReadOnlyList<Polyline2D> GetLocalPolylinesInternal(double toleranceMm = 0.05)
        => GetLocalPolylines(toleranceMm);

    public virtual List<Polyline2D> GetWorldPolylines(double toleranceMm = 0.05)
    {
        var cached = GetCachedWorldPolylines(Transform, toleranceMm);
        return new List<Polyline2D>(cached);
    }

    public virtual IReadOnlyList<Polyline2D> GetCachedWorldPolylines(Matrix2D worldTransform, double toleranceMm = 0.05)
    {
        double cacheTol = LocalGeometryDependsOnTolerance ? toleranceMm : 0.0;
        long stamp = GetGeometryStamp();
        _worldCache.TryGetValue(cacheTol, out var entry);

        if (entry != null && entry.Polylines != null && entry.WorldTransform == worldTransform && entry.Stamp == stamp)
        {
            return entry.Polylines;
        }

        bool hasExistingBounds = entry != null && entry.WorldTransform == worldTransform && entry.Stamp == stamp;
        var existingBounds = hasExistingBounds ? entry!.Bounds : Rect2D.Empty;
        return ComputeAndStoreCacheEntry(cacheTol, worldTransform, toleranceMm, stamp, hasExistingBounds, existingBounds).Polylines!;
    }

    public virtual Rect2D GetWorldBounds(double toleranceMm = 0.05)
        => GetWorldBounds(Transform, toleranceMm);

    public virtual Rect2D GetWorldBounds(Matrix2D worldTransform, double toleranceMm = 0.05)
    {
        double cacheTol = LocalGeometryDependsOnTolerance ? toleranceMm : 0.0;
        long stamp = GetGeometryStamp();
        if (_worldCache.TryGetValue(cacheTol, out var entry) && entry.WorldTransform == worldTransform && entry.Stamp == stamp)
        {
            return entry.Bounds;
        }

        var local = GetLocalPolylinesInternal(toleranceMm);
        var bounds = Rect2D.Empty;
        for (int i = 0; i < local.Count; i++)
        {
            bounds = bounds.Union(local[i].GetTransformedBounds(worldTransform));
        }

        _worldCache.Set(cacheTol, new CachedWorldGeometry(worldTransform, stamp, polylines: null, bounds));
        return bounds;
    }

    internal bool HasCachedWorldPolylines(double toleranceMm = 0.05)
    {
        double cacheTol = LocalGeometryDependsOnTolerance ? toleranceMm : 0.0;
        return _worldCache.TryGetValue(cacheTol, out var entry) && entry.Polylines != null;
    }

    private CachedWorldGeometry ComputeAndStoreCacheEntry(
        double cacheTol,
        Matrix2D worldTransform,
        double toleranceMm,
        long stamp,
        bool hasExistingBounds,
        Rect2D existingBounds)
    {
        var local = GetLocalPolylinesInternal(toleranceMm);
        ReadOnlyCollection<Polyline2D> polylines;
        var bounds = hasExistingBounds ? existingBounds : Rect2D.Empty;
        if (local.Count == 0)
        {
            polylines = EmptyPolylines;
        }
        else
        {
            var transformedPolys = new Polyline2D[local.Count];
            bool isIdentity = worldTransform == Matrix2D.Identity;
            for (int i = 0; i < local.Count; i++)
            {
                var poly = isIdentity ? local[i] : local[i].Transform(worldTransform);
                transformedPolys[i] = poly;
                if (!hasExistingBounds)
                {
                    bounds = bounds.Union(poly.GetBounds());
                }
            }
            polylines = Array.AsReadOnly(transformedPolys);
        }

        var entry = new CachedWorldGeometry(worldTransform, stamp, polylines, bounds);
        _worldCache.Set(cacheTol, entry);
        return entry;
    }

    protected void CopyCacheFrom(ShapeItem source)
    {
        _geometryVersion = source._geometryVersion;
        _worldCache = source._worldCache.Clone();
    }

    public virtual bool HitTest(Point2D worldPoint, double toleranceMm = 2.0)
        => HitTestWithTransform(worldPoint, toleranceMm, Transform);

    protected internal virtual bool HitTestWithTransform(Point2D worldPoint, double toleranceMm, Matrix2D worldTransform)
    {
        var bounds = GetWorldBounds(worldTransform);
        if (bounds.IsEmpty || !bounds.Inflate(toleranceMm).Contains(worldPoint))
        {
            return false;
        }

        var polylines = GetCachedWorldPolylines(worldTransform);
        for (int p = 0; p < polylines.Count; p++)
        {
            var poly = polylines[p];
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

    protected static bool IsPointInPolygon(Point2D p, IReadOnlyList<Point2D> poly)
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

    public virtual IEnumerable<(ShapeItem Leaf, Matrix2D WorldTransform)> EnumerateLeafShapesWithTransform()
        => EnumerateLeafShapesWithTransform(Matrix2D.Identity);

    protected internal virtual IEnumerable<(ShapeItem Leaf, Matrix2D WorldTransform)> EnumerateLeafShapesWithTransform(Matrix2D parentTransform)
    {
        yield return (this, CombineTransforms(parentTransform, Transform));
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

    protected void CopyBasePropertiesTo(ShapeItem target, bool preserveIds)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.Id = preserveIds ? Id : Guid.NewGuid();
        target.Name = Name;
        target.LayerId = LayerId;
        target.Transform = Transform;
        target.IsVisible = IsVisible;
        target.IsLocked = IsLocked;
    }

    public abstract ShapeItem CloneWithNewIds(bool preserveIds = false);
}

public sealed class LineShape : ShapeItem
{
    private double _x1;
    private double _y1;
    private double _x2;
    private double _y2;

    public double X1
    {
        get => _x1;
        set { if (_x1 == value) return; _x1 = value; InvalidateCache(); }
    }

    public double Y1
    {
        get => _y1;
        set { if (_y1 == value) return; _y1 = value; InvalidateCache(); }
    }

    public double X2
    {
        get => _x2;
        set { if (_x2 == value) return; _x2 = value; InvalidateCache(); }
    }

    public double Y2
    {
        get => _y2;
        set { if (_y2 == value) return; _y2 = value; InvalidateCache(); }
    }

    protected override bool LocalGeometryDependsOnTolerance => false;

    public LineShape() { Name = "Line"; }

    public override List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05)
    {
        var pts = new Point2D[] { new(X1, Y1), new(X2, Y2) };
        return new List<Polyline2D>(1)
        {
            new(pts, isClosed: false, takeOwnership: true)
        };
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

public abstract class SizedShape : ShapeItem
{
    private double _localWidth;
    private double _localHeight;

    protected SizedShape(double defaultWidth, double defaultHeight)
    {
        _localWidth = defaultWidth;
        _localHeight = defaultHeight;
    }

    public double LocalWidth
    {
        get => _localWidth;
        set { if (_localWidth == value) return; _localWidth = value; InvalidateCache(); }
    }

    public double LocalHeight
    {
        get => _localHeight;
        set { if (_localHeight == value) return; _localHeight = value; InvalidateCache(); }
    }

    protected virtual void OnLocalSizeChanged() { }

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
        OnLocalSizeChanged();
        double tx = signedSx < 0 ? newLeft + w : newLeft;
        double ty = signedSy < 0 ? newBottom + h : newBottom;
        Transform = new Matrix2D(signedSx, 0, 0, signedSy, tx, ty);
    }

    public void ResizeAxisAligned(double width, double height, Matrix2D originalTransform, Matrix2D scaleMatrix, double minSize = 0.1)
    {
        LocalWidth = Math.Max(minSize, width);
        LocalHeight = Math.Max(minSize, height);
        OnLocalSizeChanged();
        var pt = scaleMatrix.TransformPoint(new Point2D(originalTransform.Tx, originalTransform.Ty));
        Transform = new Matrix2D(originalTransform.M11, 0, 0, originalTransform.M22, pt.X, pt.Y);
    }

    protected void CopySizedPropertiesTo(SizedShape target, bool preserveIds)
    {
        ArgumentNullException.ThrowIfNull(target);
        CopyBasePropertiesTo(target, preserveIds);
        target.LocalWidth = LocalWidth;
        target.LocalHeight = LocalHeight;
    }
}

public sealed class RectangleShape : SizedShape
{
    private double _cornerRadius;

    public double CornerRadius
    {
        get => _cornerRadius;
        set { if (_cornerRadius == value) return; _cornerRadius = value; InvalidateCache(); }
    }

    protected override bool LocalGeometryDependsOnTolerance => _cornerRadius > 1e-4;

    public RectangleShape() : base(50, 30) { Name = "Rectangle"; }

    protected override void OnLocalSizeChanged()
    {
        CornerRadius = Math.Min(CornerRadius, Math.Min(LocalWidth, LocalHeight) * 0.5);
    }

    public override List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05)
    {
        double w = Math.Max(0.01, LocalWidth);
        double h = Math.Max(0.01, LocalHeight);
        double r = Math.Clamp(CornerRadius, 0, Math.Min(w, h) * 0.5);

        if (r <= 1e-4)
        {
            var pts = new Point2D[]
            {
                new(0, 0),
                new(w, 0),
                new(w, h),
                new(0, h)
            };
            return new List<Polyline2D>(1)
            {
                new(pts, isClosed: true, takeOwnership: true)
            };
        }

        var builder = new SKPathBuilder();
        builder.AddRoundRect(new SKRect(0, 0, (float)w, (float)h), (float)r, (float)r);
        using var path = builder.Detach();
        return PathFlattener.FlattenSKPath(path, toleranceMm);
    }

    public override ShapeItem CloneWithNewIds(bool preserveIds = false)
    {
        var clone = new RectangleShape
        {
            CornerRadius = CornerRadius
        };
        CopySizedPropertiesTo(clone, preserveIds);
        clone.CopyCacheFrom(this);
        return clone;
    }
}

public sealed class EllipseShape : SizedShape
{
    public EllipseShape() : base(40, 40) { Name = "Ellipse"; }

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
        return new List<Polyline2D>(1) { new(pts, isClosed: true, takeOwnership: true) };
    }

    public override ShapeItem CloneWithNewIds(bool preserveIds = false)
    {
        var clone = new EllipseShape();
        CopySizedPropertiesTo(clone, preserveIds);
        clone.CopyCacheFrom(this);
        return clone;
    }
}

public sealed class PathShape : ShapeItem
{
    private List<Polyline2D> _subPaths = new();

    public List<Polyline2D> SubPaths
    {
        get => _subPaths;
        set
        {
            var next = value ?? new List<Polyline2D>();
            if (ReferenceEquals(_subPaths, next)) return;
            _subPaths = next;
            InvalidateCache();
        }
    }

    protected override bool LocalGeometryDependsOnTolerance => false;

    public PathShape() { Name = "Path"; }

    internal override long GetGeometryStamp()
    {
        unchecked
        {
            long hash = base.GetGeometryStamp();
            hash = (hash * 397) ^ _subPaths.Count;
            for (int i = 0; i < _subPaths.Count; i++)
            {
                var sp = _subPaths[i];
                hash = (hash * 397) ^ sp.Points.Count;
                hash = (hash * 397) ^ (sp.IsClosed ? 1 : 0);
            }
            return hash;
        }
    }

    public override List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05)
    {
        return new List<Polyline2D>(_subPaths);
    }

    protected override IReadOnlyList<Polyline2D> GetLocalPolylinesInternal(double toleranceMm = 0.05)
        => _subPaths;

    public override ShapeItem CloneWithNewIds(bool preserveIds = false)
    {
        var clone = new PathShape
        {
            SubPaths = new List<Polyline2D>(_subPaths)
        };
        CopyBasePropertiesTo(clone, preserveIds);
        clone.CopyCacheFrom(this);
        return clone;
    }
}

public sealed class TextShape : ShapeItem
{
    private Dictionary<double, ReadOnlyCollection<Polyline2D>>? _localPolylinesByTolerance;
    private string _text = "Text";
    private string _fontFamily = "Arial";
    private double _fontSizeMm = 20;
    private bool _isBold;
    private bool _isItalic;

    internal int LocalOutlineBuildCount { get; private set; }

    public string Text
    {
        get => _text;
        set
        {
            if (string.Equals(_text, value, StringComparison.Ordinal)) return;
            _text = value;
            InvalidateLocalOutlines();
        }
    }

    public string FontFamily
    {
        get => _fontFamily;
        set
        {
            if (string.Equals(_fontFamily, value, StringComparison.Ordinal)) return;
            _fontFamily = value;
            InvalidateLocalOutlines();
        }
    }

    public double FontSizeMm
    {
        get => _fontSizeMm;
        set
        {
            if (_fontSizeMm == value) return;
            _fontSizeMm = value;
            InvalidateLocalOutlines();
        }
    }

    public bool IsBold
    {
        get => _isBold;
        set
        {
            if (_isBold == value) return;
            _isBold = value;
            InvalidateLocalOutlines();
        }
    }

    public bool IsItalic
    {
        get => _isItalic;
        set
        {
            if (_isItalic == value) return;
            _isItalic = value;
            InvalidateLocalOutlines();
        }
    }

    public TextShape() { Name = "Text"; }

    private void InvalidateLocalOutlines()
    {
        _localPolylinesByTolerance = null;
        InvalidateCache();
    }

    public override List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05)
    {
        var cached = GetLocalPolylinesInternal(toleranceMm);
        return new List<Polyline2D>(cached);
    }

    protected override IReadOnlyList<Polyline2D> GetLocalPolylinesInternal(double toleranceMm = 0.05)
    {
        if (string.IsNullOrEmpty(Text)) return EmptyPolylines;

        var localCache = _localPolylinesByTolerance;
        if (localCache != null && localCache.TryGetValue(toleranceMm, out var cached))
        {
            return cached;
        }

        LocalOutlineBuildCount++;

        var slant = IsItalic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright;
        var weight = IsBold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal;
        using var typeface = SKTypeface.FromFamilyName(FontFamily, weight, SKFontStyleWidth.Normal, slant)
                             ?? SKTypeface.Default;
        double boundedFontSizeMm = Toolpath.ToolpathLimits.ClampFontSizeMm(FontSizeMm);
        string boundedText = Toolpath.ToolpathLimits.TruncateText(Text);
        using var font = new SKFont(typeface, (float)boundedFontSizeMm);
        using var path = font.GetTextPath(boundedText, SKPoint.Empty);
        if (path == null || path.IsEmpty)
        {
            StoreLocalPolylines(toleranceMm, EmptyPolylines);
            return EmptyPolylines;
        }

        var raw = PathFlattener.FlattenSKPath(path, toleranceMm);
        if (raw.Count == 0)
        {
            StoreLocalPolylines(toleranceMm, EmptyPolylines);
            return EmptyPolylines;
        }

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

        if (double.IsInfinity(minX))
        {
            StoreLocalPolylines(toleranceMm, EmptyPolylines);
            return EmptyPolylines;
        }

        var flipped = new Polyline2D[raw.Count];
        for (int pIdx = 0; pIdx < raw.Count; pIdx++)
        {
            var poly = raw[pIdx];
            var srcPts = poly.Points;
            var pts = new Point2D[srcPts.Count];
            for (int i = 0; i < srcPts.Count; i++)
            {
                var p = srcPts[i];
                pts[i] = new Point2D(p.X - minX, -p.Y - minY);
            }
            flipped[pIdx] = new Polyline2D(pts, poly.IsClosed, takeOwnership: true);
        }

        var result = Array.AsReadOnly(flipped);
        StoreLocalPolylines(toleranceMm, result);
        return result;
    }

    private void StoreLocalPolylines(double toleranceMm, ReadOnlyCollection<Polyline2D> polylines)
    {
        _localPolylinesByTolerance ??= new Dictionary<double, ReadOnlyCollection<Polyline2D>>(2);
        _localPolylinesByTolerance[toleranceMm] = polylines;
    }

    public override ShapeItem CloneWithNewIds(bool preserveIds = false)
    {
        var clone = new TextShape
        {
            Text = Text,
            FontFamily = FontFamily,
            FontSizeMm = FontSizeMm,
            IsBold = IsBold,
            IsItalic = IsItalic
        };
        CopyBasePropertiesTo(clone, preserveIds);
        clone.CopyCacheFrom(this);
        if (_localPolylinesByTolerance is { Count: > 0 } localCache)
        {
            clone._localPolylinesByTolerance = new Dictionary<double, ReadOnlyCollection<Polyline2D>>(localCache);
        }
        return clone;
    }
}

public sealed class GroupShape : ShapeItem
{
    private sealed class CachedGroupBounds
    {
        public Matrix2D WorldTransform;
        public long Stamp;
        public Rect2D Bounds;
        public ShapeItem[] AllChildren = Array.Empty<ShapeItem>();
        public ShapeItem[] VisibleChildren = Array.Empty<ShapeItem>();
        public Matrix2D[] ChildWorldTransforms = Array.Empty<Matrix2D>();
        public Rect2D[] ChildBounds = Array.Empty<Rect2D>();
        public Dictionary<(int X, int Y), int[]> SpatialBuckets = new();
        public int[] LargeChildIndices = Array.Empty<int>();
        public double SpatialOriginX;
        public double SpatialOriginY;
        public double SpatialCellWidth;
        public double SpatialCellHeight;
        public int SpatialRadiusX;
        public int SpatialRadiusY;
        public bool SpatialGridEnabled;
        public bool Valid;
    }

    private const double MaxSpatialChildSizeMultiplier = 4.0;
    private const int MaxSpatialScanCells = 256;

    private List<ShapeItem> _children = new();
    private long _cachedGeometryStamp;
    private bool _geometryStampValid;
    private ToleranceCache<CachedGroupBounds> _groupBoundsCache;

    public List<ShapeItem> Children
    {
        get => _children;
        set
        {
            var next = value ?? new List<ShapeItem>();
            if (ReferenceEquals(_children, next)) return;
            foreach (var child in _children)
            {
                if (child != null && ReferenceEquals(child.Parent, this)) child.Parent = null;
            }
            _children = next;
            foreach (var child in _children)
            {
                if (child != null) child.Parent = this;
            }
            InvalidateCache();
        }
    }

    public GroupShape() { Name = "Group"; }

    protected override void OnCacheInvalidated()
    {
        _groupBoundsCache.Clear();
        _geometryStampValid = false;
    }

    internal override long GetGeometryStamp()
    {
        if (_geometryStampValid)
        {
            return _cachedGeometryStamp;
        }

        unchecked
        {
            long hash = base.GetGeometryStamp();
            int count = _children.Count;
            hash = (hash * 397) ^ count;
            for (int i = 0; i < count; i++)
            {
                var child = _children[i];
                hash = (hash * 397) ^ (child != null ? child.GetGeometryStamp() : 0);
            }
            _cachedGeometryStamp = hash;
            _geometryStampValid = true;
            return hash;
        }
    }

    private CachedGroupBounds GetOrCreateGroupEntry(double toleranceMm)
        => _groupBoundsCache.GetOrCreate(toleranceMm);

    private CachedGroupBounds GetValidatedGroupBoundsEntry(Matrix2D worldTransform, double toleranceMm)
    {
        var entry = GetOrCreateGroupEntry(toleranceMm);
        int childCount = _children.Count;
        if (entry.AllChildren.Length != childCount)
        {
            _geometryStampValid = false;
        }
        long stamp = GetGeometryStamp();

        if (entry.Valid &&
            entry.WorldTransform == worldTransform &&
            entry.Stamp == stamp &&
            entry.AllChildren.Length == _children.Count)
        {
            bool sameChildren = true;
            for (int i = 0; i < _children.Count; i++)
            {
                if (!ReferenceEquals(entry.AllChildren[i], _children[i]))
                {
                    sameChildren = false;
                    break;
                }
            }
            if (sameChildren)
            {
                return entry;
            }
            _geometryStampValid = false;
            stamp = GetGeometryStamp();
        }

        int totalCount = _children.Count;
        var allChildren = totalCount == 0 ? Array.Empty<ShapeItem>() : new ShapeItem[totalCount];
        int visibleCount = 0;
        for (int i = 0; i < totalCount; i++)
        {
            var child = _children[i];
            if (child == null) continue;
            child.Parent = this;
            allChildren[i] = child;
            if (child.IsVisible) visibleCount++;
        }

        var visibleChildren = visibleCount == 0 ? Array.Empty<ShapeItem>() : new ShapeItem[visibleCount];
        var childTransforms = visibleCount == 0 ? Array.Empty<Matrix2D>() : new Matrix2D[visibleCount];
        var childBounds = visibleCount == 0 ? Array.Empty<Rect2D>() : new Rect2D[visibleCount];

        var bounds = Rect2D.Empty;
        double widthSum = 0;
        double heightSum = 0;
        int vi = 0;
        for (int i = 0; i < totalCount; i++)
        {
            var child = _children[i];
            if (child == null || !child.IsVisible) continue;
            var childWorld = CombineTransforms(worldTransform, child.Transform);
            var cb = child.GetWorldBounds(childWorld, toleranceMm);
            visibleChildren[vi] = child;
            childTransforms[vi] = childWorld;
            childBounds[vi] = cb;
            bounds = bounds.Union(cb);
            if (!cb.IsEmpty)
            {
                widthSum += cb.Width;
                heightSum += cb.Height;
            }
            vi++;
        }

        entry.SpatialBuckets.Clear();
        entry.LargeChildIndices = Array.Empty<int>();
        entry.SpatialRadiusX = 0;
        entry.SpatialRadiusY = 0;
        entry.SpatialGridEnabled = false;

        if (visibleCount > 0 &&
            double.IsFinite(bounds.X) && double.IsFinite(bounds.Y) &&
            double.IsFinite(bounds.Width) && double.IsFinite(bounds.Height) &&
            double.IsFinite(widthSum) && double.IsFinite(heightSum))
        {
            double cellWidth = Math.Max(1.0, widthSum / visibleCount);
            double cellHeight = Math.Max(1.0, heightSum / visibleCount);
            if (double.IsFinite(cellWidth) && cellWidth > 0.0 &&
                double.IsFinite(cellHeight) && cellHeight > 0.0)
            {
                double maxGridChildWidth = cellWidth * MaxSpatialChildSizeMultiplier;
                double maxGridChildHeight = cellHeight * MaxSpatialChildSizeMultiplier;
                double maxBucketWidth = 0.0;
                double maxBucketHeight = 0.0;

                var bucketLists = new Dictionary<(int X, int Y), List<int>>();
                List<int>? largeChildren = null;
                bool canUseGrid = true;

                for (int i = 0; i < childBounds.Length; i++)
                {
                    var cb = childBounds[i];
                    if (cb.IsEmpty) continue;

                    if (!double.IsFinite(cb.X) || !double.IsFinite(cb.Y) ||
                        !double.IsFinite(cb.Width) || !double.IsFinite(cb.Height))
                    {
                        canUseGrid = false;
                        break;
                    }

                    if (cb.Width > maxGridChildWidth || cb.Height > maxGridChildHeight)
                    {
                        largeChildren ??= new List<int>();
                        largeChildren.Add(i);
                        continue;
                    }

                    double rawCx = Math.Floor(((cb.X + cb.Width * 0.5) - bounds.X) / cellWidth);
                    double rawCy = Math.Floor(((cb.Y + cb.Height * 0.5) - bounds.Y) / cellHeight);
                    if (!TryToInt32(rawCx, out int cx) || !TryToInt32(rawCy, out int cy))
                    {
                        largeChildren ??= new List<int>();
                        largeChildren.Add(i);
                        continue;
                    }

                    var key = (cx, cy);
                    if (!bucketLists.TryGetValue(key, out var bucket))
                    {
                        bucket = new List<int>();
                        bucketLists[key] = bucket;
                    }
                    bucket.Add(i);

                    if (cb.Width > maxBucketWidth) maxBucketWidth = cb.Width;
                    if (cb.Height > maxBucketHeight) maxBucketHeight = cb.Height;
                }

                if (canUseGrid && bucketLists.Count > 0)
                {
                    double rawRadiusX = Math.Ceiling(maxBucketWidth / (2.0 * cellWidth)) + 1.0;
                    double rawRadiusY = Math.Ceiling(maxBucketHeight / (2.0 * cellHeight)) + 1.0;
                    if (TryToInt32(rawRadiusX, out int radiusX) &&
                        TryToInt32(rawRadiusY, out int radiusY) &&
                        radiusX >= 0 && radiusY >= 0)
                    {
                        long baseWindowX = 2L * radiusX + 1L;
                        long baseWindowY = 2L * radiusY + 1L;
                        int maxBaseBudget = Math.Min(visibleCount, MaxSpatialScanCells);
                        if (baseWindowX <= maxBaseBudget && baseWindowY <= maxBaseBudget &&
                            baseWindowX * baseWindowY <= maxBaseBudget)
                        {
                            entry.SpatialOriginX = bounds.X;
                            entry.SpatialOriginY = bounds.Y;
                            entry.SpatialCellWidth = cellWidth;
                            entry.SpatialCellHeight = cellHeight;
                            entry.SpatialRadiusX = radiusX;
                            entry.SpatialRadiusY = radiusY;
                            entry.LargeChildIndices = largeChildren != null ? largeChildren.ToArray() : Array.Empty<int>();
                            foreach (var bucket in bucketLists)
                            {
                                entry.SpatialBuckets[bucket.Key] = bucket.Value.ToArray();
                            }
                            entry.SpatialGridEnabled = true;
                        }
                    }
                }
            }
        }

        entry.WorldTransform = worldTransform;
        entry.Stamp = stamp;
        entry.Bounds = bounds;
        entry.AllChildren = allChildren;
        entry.VisibleChildren = visibleChildren;
        entry.ChildWorldTransforms = childTransforms;
        entry.ChildBounds = childBounds;
        entry.Valid = true;
        return entry;
    }

    public override List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05)
    {
        var result = new List<Polyline2D>();
        foreach (var child in Children)
        {
            if (!child.IsVisible) continue;
            foreach (var poly in child.GetCachedWorldPolylines(child.Transform, toleranceMm))
            {
                result.Add(poly);
            }
        }
        return result;
    }

    public override IReadOnlyList<Polyline2D> GetCachedWorldPolylines(Matrix2D worldTransform, double toleranceMm = 0.05)
    {
        var result = new List<Polyline2D>();
        for (int i = 0; i < _children.Count; i++)
        {
            var child = _children[i];
            if (!child.IsVisible) continue;
            var childWorld = CombineTransforms(worldTransform, child.Transform);
            var childPolys = child.GetCachedWorldPolylines(childWorld, toleranceMm);
            for (int j = 0; j < childPolys.Count; j++)
            {
                result.Add(childPolys[j]);
            }
        }
        return result;
    }

    public override Rect2D GetWorldBounds(Matrix2D worldTransform, double toleranceMm = 0.05)
    {
        return GetValidatedGroupBoundsEntry(worldTransform, toleranceMm).Bounds;
    }

    protected internal override bool HitTestWithTransform(Point2D worldPoint, double toleranceMm, Matrix2D worldTransform)
    {
        var entry = GetValidatedGroupBoundsEntry(worldTransform, 0.05);
        var bounds = entry.Bounds;
        if (bounds.IsEmpty || !bounds.Inflate(toleranceMm).Contains(worldPoint))
        {
            return false;
        }

        double px = worldPoint.X;
        double py = worldPoint.Y;
        var childBounds = entry.ChildBounds;
        var visibleChildren = entry.VisibleChildren;
        var childTransforms = entry.ChildWorldTransforms;

        if (entry.SpatialGridEnabled &&
            TryComputeSpatialWindow(px, entry.SpatialOriginX, entry.SpatialCellWidth, entry.SpatialRadiusX, toleranceMm, out int minCx, out int maxCx, out long spanX) &&
            TryComputeSpatialWindow(py, entry.SpatialOriginY, entry.SpatialCellHeight, entry.SpatialRadiusY, toleranceMm, out int minCy, out int maxCy, out long spanY))
        {
            int scanBudget = Math.Min(visibleChildren.Length, MaxSpatialScanCells);
            if (spanX <= scanBudget && spanY <= scanBudget && spanX * spanY <= scanBudget)
            {
                var largeChildren = entry.LargeChildIndices;
                for (int li = 0; li < largeChildren.Length; li++)
                {
                    if (HitTestChildAt(largeChildren[li], worldPoint, px, py, toleranceMm, childBounds, visibleChildren, childTransforms))
                    {
                        return true;
                    }
                }

                for (long cy = minCy; cy <= maxCy; cy++)
                {
                    for (long cx = minCx; cx <= maxCx; cx++)
                    {
                        if (!entry.SpatialBuckets.TryGetValue(((int)cx, (int)cy), out var candidates)) continue;
                        for (int ci = 0; ci < candidates.Length; ci++)
                        {
                            if (HitTestChildAt(candidates[ci], worldPoint, px, py, toleranceMm, childBounds, visibleChildren, childTransforms))
                            {
                                return true;
                            }
                        }
                    }
                }

                return false;
            }
        }

        for (int i = 0; i < visibleChildren.Length; i++)
        {
            if (HitTestChildAt(i, worldPoint, px, py, toleranceMm, childBounds, visibleChildren, childTransforms))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryToInt32(double value, out int result)
    {
        if (double.IsFinite(value) && value >= int.MinValue && value <= int.MaxValue)
        {
            result = (int)value;
            return true;
        }

        result = 0;
        return false;
    }

    private static bool TryComputeSpatialWindow(
        double worldCoord,
        double origin,
        double cellSize,
        int baseRadius,
        double toleranceMm,
        out int minCell,
        out int maxCell,
        out long cellSpan)
    {
        minCell = 0;
        maxCell = 0;
        cellSpan = 0;

        if (!double.IsFinite(worldCoord) || !double.IsFinite(origin) || !double.IsFinite(cellSize) || cellSize <= 0.0 ||
            !double.IsFinite(toleranceMm) || toleranceMm < 0.0)
        {
            return false;
        }

        double rawQueryCell = Math.Floor((worldCoord - origin) / cellSize);
        double rawTolCells = Math.Ceiling(toleranceMm / cellSize);
        if (!double.IsFinite(rawQueryCell) || !double.IsFinite(rawTolCells))
        {
            return false;
        }

        double rawRadius = baseRadius + rawTolCells;
        double rawMin = rawQueryCell - rawRadius;
        double rawMax = rawQueryCell + rawRadius;
        if (!TryToInt32(rawMin, out minCell) || !TryToInt32(rawMax, out maxCell))
        {
            return false;
        }

        cellSpan = (long)maxCell - minCell + 1L;
        return cellSpan > 0;
    }

    private static bool HitTestChildAt(
        int index,
        Point2D worldPoint,
        double px,
        double py,
        double toleranceMm,
        Rect2D[] childBounds,
        ShapeItem[] visibleChildren,
        Matrix2D[] childTransforms)
    {
        var cb = childBounds[index];
        if (cb.IsEmpty ||
            px < cb.X - toleranceMm || px > cb.X + cb.Width + toleranceMm ||
            py < cb.Y - toleranceMm || py > cb.Y + cb.Height + toleranceMm)
        {
            return false;
        }

        return visibleChildren[index].HitTestWithTransform(worldPoint, toleranceMm, childTransforms[index]);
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

    protected internal override IEnumerable<(ShapeItem Leaf, Matrix2D WorldTransform)> EnumerateLeafShapesWithTransform(Matrix2D parentTransform)
    {
        var combined = CombineTransforms(parentTransform, Transform);
        foreach (var child in _children)
        {
            if (!child.IsVisible) continue;
            foreach (var entry in child.EnumerateLeafShapesWithTransform(combined))
            {
                yield return entry;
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

    internal List<ShapeItem> DetachChildrenWithBakedTransform()
    {
        var detached = _children;
        bool hasTransform = Transform != Matrix2D.Identity;
        for (int i = 0; i < detached.Count; i++)
        {
            var child = detached[i];
            if (child == null) continue;
            if (ReferenceEquals(child.Parent, this))
            {
                child.Parent = null;
            }
            if (hasTransform)
            {
                child.Transform = Matrix2D.Multiply(Transform, child.Transform);
            }
        }
        _children = new List<ShapeItem>();
        InvalidateCache();
        return detached;
    }

    public override ShapeItem CloneWithNewIds(bool preserveIds = false)
    {
        var clone = new GroupShape
        {
            Children = Children.Select(c => c.CloneWithNewIds(preserveIds)).ToList()
        };
        CopyBasePropertiesTo(clone, preserveIds);
        clone.CopyCacheFrom(this);
        return clone;
    }
}
