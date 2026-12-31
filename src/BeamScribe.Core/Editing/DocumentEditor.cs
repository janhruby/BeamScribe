using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Editing;

public static class DocumentEditor
{
    public const double MaxOffsetMm = ShapeGeometryOperations.MaxOffsetMm;

    public static IReadOnlyList<string> LayerPalette => LayerOperations.LayerPalette;

    public static List<ShapeItem> GetSelectedShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds) =>
        SelectionQueryHelper.GetSelectedShapes(doc, selectedIds);

    public static SelectionSummary GetSelectionSummary(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds) =>
        SelectionQueryHelper.GetSelectionSummary(doc, selectedIds);

    public static Rect2D GetSelectionBounds(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds) =>
        SelectionQueryHelper.GetSelectionBounds(doc, selectedIds);

    public static bool DeleteShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, UndoRedoManager undo)
    {
        if (selectedIds.Count == 0) return false;
        undo.PushCheckpoint("Delete", doc);
        doc.Shapes.RemoveAll(s => selectedIds.Contains(s.Id));
        return true;
    }

    public static GroupShape? GroupShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, UndoRedoManager undo)
    {
        var selected = SelectionQueryHelper.GetSelectedShapes(doc, selectedIds);
        if (selected.Count < 2) return null;

        undo.PushCheckpoint("Group", doc);
        doc.Shapes.RemoveAll(s => selectedIds.Contains(s.Id));
        var group = new GroupShape
        {
            Name = "Group",
            LayerId = selected[0].LayerId,
            Children = selected
        };
        doc.Shapes.Add(group);
        return group;
    }

    public static List<ShapeItem> UngroupShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, UndoRedoManager undo)
    {
        var groups = SelectionQueryHelper.GetSelectedShapes(doc, selectedIds).OfType<GroupShape>().ToList();
        var result = new List<ShapeItem>();
        if (groups.Count == 0) return result;

        undo.PushCheckpoint("Ungroup", doc);
        foreach (var g in groups)
        {
            int idx = doc.Shapes.IndexOf(g);
            var children = g.DetachChildrenWithBakedTransform();
            doc.Shapes.Remove(g);
            if (idx >= 0 && idx <= doc.Shapes.Count)
                doc.Shapes.InsertRange(idx, children);
            else
                doc.Shapes.AddRange(children);
            result.AddRange(children);
        }
        return result;
    }

    public static bool HasClosedGeometry(ShapeItem shape) => ShapeGeometryOperations.HasClosedGeometry(shape);

    public static bool HasClosedGeometry(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds) =>
        ShapeGeometryOperations.HasClosedGeometry(doc, selectedIds);

    public static List<ShapeItem> ComputeOffsetShapes(
        IReadOnlyList<ShapeItem> selectedShapes,
        IReadOnlySet<Guid> validLayerIds,
        Guid defaultLayerId,
        double offsetMm,
        OffsetCornerStyle cornerStyle = OffsetCornerStyle.Round,
        double curveToleranceMm = MachineProfileLimits.DefaultCurveToleranceMm) =>
        ShapeGeometryOperations.ComputeOffsetShapes(selectedShapes, validLayerIds, defaultLayerId, offsetMm, cornerStyle, curveToleranceMm);

    public static List<ShapeItem> ComputeGridArray(
        IReadOnlyList<ShapeItem> selectedShapes,
        Rect2D selectionBounds,
        int rows,
        int columns,
        double xGapMm,
        double yGapMm) =>
        ShapeGeometryOperations.ComputeGridArray(selectedShapes, selectionBounds, rows, columns, xGapMm, yGapMm);

    public static bool AlignShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, AlignMode mode, UndoRedoManager undo) =>
        ShapeTransformOperations.AlignShapes(doc, selectedIds, mode, undo);

    public static bool CenterOnBed(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, MachineProfile machine, UndoRedoManager undo) =>
        ShapeTransformOperations.CenterOnBed(doc, selectedIds, machine, undo);

    public static bool FlipShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, bool horizontal, UndoRedoManager undo) =>
        ShapeTransformOperations.FlipShapes(doc, selectedIds, horizontal, undo);

    public static bool NudgeShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, double dx, double dy, UndoRedoManager undo) =>
        ShapeTransformOperations.NudgeShapes(doc, selectedIds, dx, dy, undo);

    public static bool ApplyNumericTransform(
        LaserDocument doc,
        IReadOnlyCollection<Guid> selectedIds,
        AnchorPoint anchor,
        double targetX,
        double targetY,
        double targetW,
        double targetH,
        UndoRedoManager undo) =>
        ShapeTransformOperations.ApplyNumericTransform(doc, selectedIds, anchor, targetX, targetY, targetW, targetH, undo);

    public static bool ApplyNumericRotation(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, double targetDeg, UndoRedoManager undo) =>
        ShapeTransformOperations.ApplyNumericRotation(doc, selectedIds, targetDeg, undo);

    public static bool ApplyCornerRadius(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, double radius, UndoRedoManager undo) =>
        ShapeTransformOperations.ApplyCornerRadius(doc, selectedIds, radius, undo);

    public static bool AssignLayer(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, Guid layerId, UndoRedoManager undo) =>
        LayerOperations.AssignLayer(doc, selectedIds, layerId, undo);

    public static LaserLayer AddLayer(LaserDocument doc, UndoRedoManager undo) =>
        LayerOperations.AddLayer(doc, undo);

    public static LaserLayer AddLayerAndAssignShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, UndoRedoManager undo) =>
        LayerOperations.AddLayerAndAssignShapes(doc, selectedIds, undo);

    public static LaserLayer? DeleteLayer(LaserDocument doc, LaserLayer? target, UndoRedoManager undo) =>
        LayerOperations.DeleteLayer(doc, target, undo);

    public static bool MoveLayer(LaserDocument doc, LaserLayer? target, int delta, UndoRedoManager undo) =>
        LayerOperations.MoveLayer(doc, target, delta, undo);
}
