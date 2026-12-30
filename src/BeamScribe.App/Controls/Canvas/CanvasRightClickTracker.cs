using BeamScribe.App.ViewModels;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Controls;

internal sealed class CanvasRightClickTracker
{
    private enum PendingRightClickTarget { None, Shape, MultiSelectionBounds }

    private PendingRightClickTarget _target = PendingRightClickTarget.None;
    private Guid? _shapeId;

    public bool HasPending => _target != PendingRightClickTarget.None;

    public void Clear()
    {
        _target = PendingRightClickTarget.None;
        _shapeId = null;
    }

    public bool HandleRightMouseDown(
        Point2D world,
        LaserDocument document,
        SelectionState selection,
        Func<Point2D, ShapeItem?> hitTestShape)
    {
        Clear();

        var hit = hitTestShape(world);
        if (hit != null)
        {
            _target = PendingRightClickTarget.Shape;
            _shapeId = hit.Id;
            return true;
        }

        var selBounds = selection.GetSelectionBounds(document);
        if (selection.SelectedIds.Count > 1 && !selBounds.IsEmpty && selBounds.Contains(world))
        {
            _target = PendingRightClickTarget.MultiSelectionBounds;
            return true;
        }

        return false;
    }

    public bool HandleRightMouseUp(
        Point2D world,
        bool isInsideCanvas,
        LaserDocument document,
        SelectionState selection,
        Func<Point2D, ShapeItem?> hitTestShape,
        out bool selectionChanged)
    {
        selectionChanged = false;
        var pendingTarget = _target;
        var pendingShapeId = _shapeId;
        Clear();

        if (!isInsideCanvas || pendingTarget == PendingRightClickTarget.None)
        {
            return false;
        }

        if (!MatchesTarget(document, selection, world, pendingTarget, pendingShapeId, hitTestShape))
        {
            return false;
        }

        var hit = hitTestShape(world);
        if (hit != null)
        {
            if (!selection.SelectedIds.Contains(hit.Id))
            {
                selection.SelectSingle(hit.Id);
                selectionChanged = true;
            }
            return true;
        }

        var selBounds = selection.GetSelectionBounds(document);
        return selection.SelectedIds.Count > 1 && !selBounds.IsEmpty && selBounds.Contains(world);
    }

    private static bool MatchesTarget(
        LaserDocument document,
        SelectionState selection,
        Point2D world,
        PendingRightClickTarget pendingTarget,
        Guid? pendingShapeId,
        Func<Point2D, ShapeItem?> hitTestShape)
    {
        if (pendingTarget == PendingRightClickTarget.Shape)
        {
            var hit = hitTestShape(world);
            return hit != null && hit.Id == pendingShapeId;
        }

        if (pendingTarget == PendingRightClickTarget.MultiSelectionBounds)
        {
            if (hitTestShape(world) != null) return false;
            var selBounds = selection.GetSelectionBounds(document);
            return selection.SelectedIds.Count > 1 && !selBounds.IsEmpty && selBounds.Contains(world);
        }

        return false;
    }
}
