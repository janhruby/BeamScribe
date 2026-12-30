using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Editing;

public interface IDocumentHitTester
{
    ShapeItem? HitTestShape(LaserDocument document, Point2D world, double hitTolMm);
    void CollectShapesInMarquee(LaserDocument document, Rect2D box, List<Guid> results);
    bool IsShapeLayerVisible(LaserDocument document, ShapeItem shape);
}
