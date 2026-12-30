using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Editing;

public sealed class DocumentHitTester : IDocumentHitTester
{
    private readonly Dictionary<Guid, bool> _layerVisibility = new();

    internal int LastBoundsCulledShapeCount { get; private set; }
    internal int LastLayerVisibilityCheckCount { get; private set; }
    internal int LastLayerMapBuildCount { get; private set; }

    public ShapeItem? HitTestShape(LaserDocument document, Point2D world, double hitTolMm)
    {
        ArgumentNullException.ThrowIfNull(document);

        LastBoundsCulledShapeCount = 0;
        LastLayerVisibilityCheckCount = 0;
        LastLayerMapBuildCount = 0;

        bool layerMapReady = false;
        var shapes = document.Shapes;
        for (int i = shapes.Count - 1; i >= 0; i--)
        {
            var shape = shapes[i];
            if (!shape.IsVisible) continue;

            var bounds = shape.GetWorldBounds();
            if (bounds.IsEmpty || !bounds.Inflate(hitTolMm).Contains(world))
            {
                LastBoundsCulledShapeCount++;
                continue;
            }

            if (!layerMapReady)
            {
                PopulateLayerVisibilityMap(document);
                layerMapReady = true;
            }

            LastLayerVisibilityCheckCount++;
            if (!IsShapeLayerVisible(shape, _layerVisibility)) continue;

            if (shape.HitTest(world, hitTolMm))
            {
                return shape;
            }
        }

        return null;
    }

    public void CollectShapesInMarquee(LaserDocument document, Rect2D box, List<Guid> results)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(results);

        LastBoundsCulledShapeCount = 0;
        LastLayerVisibilityCheckCount = 0;
        LastLayerMapBuildCount = 0;

        if (box.IsEmpty) return;

        bool layerMapReady = false;
        var shapes = document.Shapes;
        for (int i = 0; i < shapes.Count; i++)
        {
            var shape = shapes[i];
            if (!shape.IsVisible) continue;

            var bounds = shape.GetWorldBounds();
            if (bounds.IsEmpty || !box.Intersects(bounds))
            {
                LastBoundsCulledShapeCount++;
                continue;
            }

            if (!layerMapReady)
            {
                PopulateLayerVisibilityMap(document);
                layerMapReady = true;
            }

            LastLayerVisibilityCheckCount++;
            if (!IsShapeLayerVisible(shape, _layerVisibility)) continue;

            results.Add(shape.Id);
        }
    }

    public bool IsShapeLayerVisible(LaserDocument document, ShapeItem shape)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(shape);

        PopulateLayerVisibilityMap(document);
        return IsShapeLayerVisible(shape, _layerVisibility);
    }

    private void PopulateLayerVisibilityMap(LaserDocument document)
    {
        _layerVisibility.Clear();
        var layers = document.Layers;
        for (int i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            _layerVisibility.TryAdd(layer.Id, layer.IsVisible);
        }
        LastLayerMapBuildCount++;
    }

    private static bool IsShapeLayerVisible(ShapeItem shape, Dictionary<Guid, bool> layerVisibility)
    {
        if (shape is GroupShape group)
        {
            var children = group.Children;
            for (int i = 0; i < children.Count; i++)
            {
                var child = children[i];
                if (child == null || !child.IsVisible) continue;
                if (IsShapeLayerVisible(child, layerVisibility)) return true;
            }
            return false;
        }

        return !layerVisibility.TryGetValue(shape.LayerId, out bool isVisible) || isVisible;
    }
}
