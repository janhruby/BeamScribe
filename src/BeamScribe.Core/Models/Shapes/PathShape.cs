using BeamScribe.Core.Geometry;

namespace BeamScribe.Core.Models;

public sealed class PathShape : ShapeItem
{
    public List<Polyline2D> SubPaths
    {
        get;
        set
        {
            var next = value ?? [];
            if (ReferenceEquals(field, next)) return;
            field = next;
            InvalidateCache();
        }
    } = [];

    protected override bool LocalGeometryDependsOnTolerance => false;

    public PathShape() => Name = "Path";

    internal override long GetGeometryStamp()
    {
        unchecked
        {
            long hash = base.GetGeometryStamp();
            var subPaths = SubPaths;
            hash = (hash * 397) ^ subPaths.Count;
            for (int i = 0; i < subPaths.Count; i++)
            {
                var sp = subPaths[i];
                hash = (hash * 397) ^ sp.Points.Count;
                hash = (hash * 397) ^ (sp.IsClosed ? 1 : 0);
            }
            return hash;
        }
    }

    public override List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05) => [.. SubPaths];

    protected override IReadOnlyList<Polyline2D> GetLocalPolylinesInternal(double toleranceMm = 0.05) => SubPaths;

    public override ShapeItem CloneWithNewIds(bool preserveIds = false)
    {
        var clone = new PathShape
        {
            SubPaths = [.. SubPaths]
        };
        CopyBasePropertiesTo(clone, preserveIds);
        clone.CopyCacheFrom(this);
        return clone;
    }
}
