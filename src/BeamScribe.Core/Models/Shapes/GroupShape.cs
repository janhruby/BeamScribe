using BeamScribe.Core.Geometry;

namespace BeamScribe.Core.Models;

public sealed class GroupShape : ShapeItem
{
    private long _cachedGeometryStamp;
    private bool _geometryStampValid;
    private ToleranceCache<GroupSpatialIndex> _groupBoundsCache;

    public List<ShapeItem> Children
    {
        get;
        set
        {
            var next = value ?? [];
            if (ReferenceEquals(field, next)) return;
            foreach (var child in field)
            {
                if (child != null && ReferenceEquals(child.Parent, this)) child.Parent = null;
            }
            field = next;
            foreach (var child in field)
            {
                if (child != null) child.Parent = this;
            }
            InvalidateCache();
        }
    } = [];

    public GroupShape() => Name = "Group";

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
            var children = Children;
            hash = (hash * 397) ^ children.Count;
            for (int i = 0; i < children.Count; i++)
            {
                var child = children[i];
                hash = (hash * 397) ^ (child != null ? child.GetGeometryStamp() : 0);
            }
            _cachedGeometryStamp = hash;
            _geometryStampValid = true;
            return hash;
        }
    }

    private GroupSpatialIndex GetValidatedGroupBoundsEntry(Matrix2D worldTransform, double toleranceMm)
    {
        var entry = _groupBoundsCache.GetOrCreate(toleranceMm);
        var children = Children;
        int totalCount = children.Count;
        if (entry.AllChildren.Length != totalCount)
        {
            _geometryStampValid = false;
        }
        long stamp = GetGeometryStamp();

        if (entry.Valid &&
            entry.WorldTransform == worldTransform &&
            entry.Stamp == stamp &&
            entry.MatchesChildren(children))
        {
            return entry;
        }

        if (entry.Valid && entry.WorldTransform == worldTransform && entry.Stamp == stamp)
        {
            _geometryStampValid = false;
            stamp = GetGeometryStamp();
        }

        var allChildren = totalCount == 0 ? [] : new ShapeItem[totalCount];
        int visibleCount = 0;
        for (int i = 0; i < totalCount; i++)
        {
            var child = children[i];
            if (child == null) continue;
            child.Parent = this;
            allChildren[i] = child;
            if (child.IsVisible) visibleCount++;
        }

        var visibleChildren = visibleCount == 0 ? [] : new ShapeItem[visibleCount];
        var childTransforms = visibleCount == 0 ? [] : new Matrix2D[visibleCount];
        var childBounds = visibleCount == 0 ? [] : new Rect2D[visibleCount];

        var bounds = Rect2D.Empty;
        double widthSum = 0;
        double heightSum = 0;
        int vi = 0;
        for (int i = 0; i < totalCount; i++)
        {
            var child = children[i];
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

        entry.PopulateSpatialGrid(bounds, childBounds, visibleCount, widthSum, heightSum);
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
            result.AddRange(child.GetCachedWorldPolylines(child.Transform, toleranceMm));
        }
        return result;
    }

    public override IReadOnlyList<Polyline2D> GetCachedWorldPolylines(Matrix2D worldTransform, double toleranceMm = 0.05)
    {
        var result = new List<Polyline2D>();
        var children = Children;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (!child.IsVisible) continue;
            var childWorld = CombineTransforms(worldTransform, child.Transform);
            result.AddRange(child.GetCachedWorldPolylines(childWorld, toleranceMm));
        }
        return result;
    }

    public override Rect2D GetWorldBounds(Matrix2D worldTransform, double toleranceMm = 0.05)
        => GetValidatedGroupBoundsEntry(worldTransform, toleranceMm).Bounds;

    protected internal override bool HitTestWithTransform(Point2D worldPoint, double toleranceMm, Matrix2D worldTransform)
    {
        var entry = GetValidatedGroupBoundsEntry(worldTransform, 0.05);
        if (entry.Bounds.IsEmpty || !entry.Bounds.Inflate(toleranceMm).Contains(worldPoint))
        {
            return false;
        }

        return entry.HitTest(worldPoint, toleranceMm);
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
        foreach (var child in Children)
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
        var detached = Children;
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
        Children = [];
        InvalidateCache();
        return detached;
    }

    public override ShapeItem CloneWithNewIds(bool preserveIds = false)
    {
        var clone = new GroupShape
        {
            Children = [.. Children.Select(c => c.CloneWithNewIds(preserveIds))]
        };
        CopyBasePropertiesTo(clone, preserveIds);
        clone.CopyCacheFrom(this);
        return clone;
    }
}
