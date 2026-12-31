using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Editing;

public interface IDocumentEditor
{
    IReadOnlyList<string> LayerPalette { get; }

    List<ShapeItem> GetSelectedShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds);
    SelectionSummary GetSelectionSummary(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds);
    Rect2D GetSelectionBounds(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds);

    bool DeleteShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, UndoRedoManager undo);
    GroupShape? GroupShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, UndoRedoManager undo);
    List<ShapeItem> UngroupShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, UndoRedoManager undo);

    bool HasClosedGeometry(ShapeItem shape);
    bool HasClosedGeometry(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds);

    List<ShapeItem> ComputeOffsetShapes(
        IReadOnlyList<ShapeItem> selectedShapes,
        IReadOnlySet<Guid> validLayerIds,
        Guid defaultLayerId,
        double offsetMm,
        OffsetCornerStyle cornerStyle = OffsetCornerStyle.Round,
        double curveToleranceMm = MachineProfileLimits.DefaultCurveToleranceMm);

    List<ShapeItem> ComputeGridArray(
        IReadOnlyList<ShapeItem> selectedShapes,
        Rect2D selectionBounds,
        int rows,
        int columns,
        double xGapMm,
        double yGapMm);

    bool AlignShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, AlignMode mode, UndoRedoManager undo);
    bool CenterOnBed(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, MachineProfile machine, UndoRedoManager undo);
    bool FlipShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, bool horizontal, UndoRedoManager undo);
    bool NudgeShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, double dx, double dy, UndoRedoManager undo);

    bool ApplyNumericTransform(
        LaserDocument doc,
        IReadOnlyCollection<Guid> selectedIds,
        AnchorPoint anchor,
        double targetX,
        double targetY,
        double targetW,
        double targetH,
        UndoRedoManager undo);

    bool ApplyNumericRotation(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, double targetDeg, UndoRedoManager undo);
    bool ApplyCornerRadius(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, double radius, UndoRedoManager undo);

    bool AssignLayer(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, Guid layerId, UndoRedoManager undo);
    LaserLayer AddLayer(LaserDocument doc, UndoRedoManager undo);
    LaserLayer AddLayerAndAssignShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, UndoRedoManager undo);
    LaserLayer? DeleteLayer(LaserDocument doc, LaserLayer? target, UndoRedoManager undo);
    bool MoveLayer(LaserDocument doc, LaserLayer? target, int delta, UndoRedoManager undo);
}
