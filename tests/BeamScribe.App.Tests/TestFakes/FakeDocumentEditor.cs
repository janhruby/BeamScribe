using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Tests.TestFakes;

internal sealed class FakeDocumentEditor : IDocumentEditor
{
    private readonly DocumentEditorService _inner = new();

    public Func<IReadOnlyList<ShapeItem>, IReadOnlySet<Guid>, Guid, double, OffsetCornerStyle, double, List<ShapeItem>>? ComputeOffsetShapesHandler { get; set; }
    public Func<IReadOnlyList<ShapeItem>, Rect2D, int, int, double, double, List<ShapeItem>>? ComputeGridArrayHandler { get; set; }

    public List<ShapeItem> GetSelectedShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds) =>
        _inner.GetSelectedShapes(doc, selectedIds);

    public SelectionSummary GetSelectionSummary(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds) =>
        _inner.GetSelectionSummary(doc, selectedIds);

    public Rect2D GetSelectionBounds(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds) =>
        _inner.GetSelectionBounds(doc, selectedIds);

    public IReadOnlyList<string> LayerPalette => _inner.LayerPalette;

    public bool HasClosedGeometry(ShapeItem shape) =>
        _inner.HasClosedGeometry(shape);

    public bool HasClosedGeometry(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds) =>
        _inner.HasClosedGeometry(doc, selectedIds);

    public bool AlignShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, AlignMode mode, UndoRedoManager undo) =>
        _inner.AlignShapes(doc, selectedIds, mode, undo);

    public bool CenterOnBed(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, MachineProfile machine, UndoRedoManager undo) =>
        _inner.CenterOnBed(doc, selectedIds, machine, undo);

    public bool FlipShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, bool horizontal, UndoRedoManager undo) =>
        _inner.FlipShapes(doc, selectedIds, horizontal, undo);

    public bool NudgeShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, double dx, double dy, UndoRedoManager undo) =>
        _inner.NudgeShapes(doc, selectedIds, dx, dy, undo);

    public bool ApplyNumericTransform(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, AnchorPoint anchor, double targetX, double targetY, double targetW, double targetH, UndoRedoManager undo) =>
        _inner.ApplyNumericTransform(doc, selectedIds, anchor, targetX, targetY, targetW, targetH, undo);

    public bool ApplyNumericRotation(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, double targetDegrees, UndoRedoManager undo) =>
        _inner.ApplyNumericRotation(doc, selectedIds, targetDegrees, undo);

    public bool ApplyCornerRadius(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, double radiusMm, UndoRedoManager undo) =>
        _inner.ApplyCornerRadius(doc, selectedIds, radiusMm, undo);

    public GroupShape? GroupShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, UndoRedoManager undo) =>
        _inner.GroupShapes(doc, selectedIds, undo);

    public List<ShapeItem> UngroupShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, UndoRedoManager undo) =>
        _inner.UngroupShapes(doc, selectedIds, undo);

    public bool DeleteShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, UndoRedoManager undo) =>
        _inner.DeleteShapes(doc, selectedIds, undo);

    public List<ShapeItem> ComputeGridArray(IReadOnlyList<ShapeItem> selected, Rect2D selectionBounds, int rows, int columns, double xGapMm, double yGapMm) =>
        ComputeGridArrayHandler is not null
            ? ComputeGridArrayHandler(selected, selectionBounds, rows, columns, xGapMm, yGapMm)
            : _inner.ComputeGridArray(selected, selectionBounds, rows, columns, xGapMm, yGapMm);

    public List<ShapeItem> ComputeOffsetShapes(IReadOnlyList<ShapeItem> selected, IReadOnlySet<Guid> validLayerIds, Guid defaultLayerId, double offsetMm, OffsetCornerStyle cornerStyle, double curveToleranceMm) =>
        ComputeOffsetShapesHandler is not null
            ? ComputeOffsetShapesHandler(selected, validLayerIds, defaultLayerId, offsetMm, cornerStyle, curveToleranceMm)
            : _inner.ComputeOffsetShapes(selected, validLayerIds, defaultLayerId, offsetMm, cornerStyle, curveToleranceMm);

    public LaserLayer AddLayer(LaserDocument doc, UndoRedoManager undo) =>
        _inner.AddLayer(doc, undo);

    public LaserLayer? DeleteLayer(LaserDocument doc, LaserLayer? selectedLayer, UndoRedoManager undo) =>
        _inner.DeleteLayer(doc, selectedLayer, undo);

    public bool MoveLayer(LaserDocument doc, LaserLayer? selectedLayer, int direction, UndoRedoManager undo) =>
        _inner.MoveLayer(doc, selectedLayer, direction, undo);

    public bool AssignLayer(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, Guid targetLayerId, UndoRedoManager undo) =>
        _inner.AssignLayer(doc, selectedIds, targetLayerId, undo);

    public LaserLayer AddLayerAndAssignShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, UndoRedoManager undo) =>
        _inner.AddLayerAndAssignShapes(doc, selectedIds, undo);
}
