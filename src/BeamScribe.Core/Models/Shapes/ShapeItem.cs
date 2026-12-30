using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using BeamScribe.Core.Geometry;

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
    protected static readonly ReadOnlyCollection<Polyline2D> EmptyPolylines = Array.AsReadOnly<Polyline2D>([]);

    private sealed record CachedWorldGeometry(
        Matrix2D WorldTransform,
        long Stamp,
        ReadOnlyCollection<Polyline2D>? Polylines,
        Rect2D Bounds);

    private long _geometryVersion;
    private ToleranceCache<CachedWorldGeometry> _worldCache;

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public Guid LayerId { get; set; }
    internal ShapeItem? Parent { get; set; }

    public Matrix2D Transform
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateCache();
        }
    } = Matrix2D.Identity;

    public bool IsVisible
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateCache();
        }
    } = true;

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

        _worldCache.Set(cacheTol, new CachedWorldGeometry(worldTransform, stamp, Polylines: null, bounds));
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

        return ShapeHitTestGeometry.HitTestPolylines(GetCachedWorldPolylines(worldTransform), worldPoint, toleranceMm);
    }

    protected static bool IsPointInPolygon(Point2D p, IReadOnlyList<Point2D> poly)
        => ShapeHitTestGeometry.IsPointInPolygon(p, poly);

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
        => Transform = Matrix2D.Multiply(Matrix2D.CreateTranslation(dx, dy), Transform);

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
        => Transform = Matrix2D.Multiply(Matrix2D.CreateScale(-1, 1, centerX, 0), Transform);

    public void FlipVertical(double centerY)
        => Transform = Matrix2D.Multiply(Matrix2D.CreateScale(1, -1, 0, centerY), Transform);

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
