using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Editing;

public static class ShapeTransformOperations
{
    public static bool AlignShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, AlignMode mode, UndoRedoManager undo)
    {
        var selected = SelectionQueryHelper.GetSelectedShapes(doc, selectedIds);
        if (selected.Count < 2) return false;

        var selBounds = SelectionQueryHelper.GetSelectionBounds(doc, selectedIds);
        undo.PushCheckpoint("Align", doc);

        foreach (var s in selected)
        {
            var sb = s.GetWorldBounds();
            if (sb.IsEmpty) continue;

            var (dx, dy) = mode switch
            {
                AlignMode.Left => (selBounds.MinX - sb.MinX, 0.0),
                AlignMode.Right => (selBounds.MaxX - sb.MaxX, 0.0),
                AlignMode.CenterX => (selBounds.Center.X - sb.Center.X, 0.0),
                AlignMode.Top => (0.0, selBounds.MaxY - sb.MaxY),
                AlignMode.Bottom => (0.0, selBounds.MinY - sb.MinY),
                AlignMode.CenterY => (0.0, selBounds.Center.Y - sb.Center.Y),
                _ => (0.0, 0.0)
            };

            if (Math.Abs(dx) > 1e-6 || Math.Abs(dy) > 1e-6)
            {
                s.TranslateWorld(dx, dy);
            }
        }
        return true;
    }

    public static bool CenterOnBed(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, MachineProfile machine, UndoRedoManager undo)
    {
        var selected = SelectionQueryHelper.GetSelectedShapes(doc, selectedIds);
        if (selected.Count == 0) return false;

        var b = SelectionQueryHelper.GetSelectionBounds(doc, selectedIds);
        if (b.IsEmpty) return false;

        double dx = machine.WorkAreaWidthMm * 0.5 - b.Center.X;
        double dy = machine.WorkAreaHeightMm * 0.5 - b.Center.Y;
        undo.PushCheckpoint("Center on Bed", doc);
        foreach (var s in selected) s.TranslateWorld(dx, dy);
        return true;
    }

    public static bool FlipShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, bool horizontal, UndoRedoManager undo)
    {
        var selected = SelectionQueryHelper.GetSelectedShapes(doc, selectedIds);
        if (selected.Count == 0) return false;

        var center = SelectionQueryHelper.GetSelectionBounds(doc, selectedIds).Center;
        undo.PushCheckpoint(horizontal ? "Flip Horizontal" : "Flip Vertical", doc);
        foreach (var s in selected)
        {
            if (horizontal) s.FlipHorizontal(center.X);
            else s.FlipVertical(center.Y);
        }
        return true;
    }

    public static bool NudgeShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, double dx, double dy, UndoRedoManager undo)
    {
        var selected = SelectionQueryHelper.GetSelectedShapes(doc, selectedIds);
        if (selected.Count == 0 || (Math.Abs(dx) < 1e-6 && Math.Abs(dy) < 1e-6)) return false;

        undo.PushCheckpoint("Nudge", doc);
        foreach (var s in selected) s.TranslateWorld(dx, dy);
        return true;
    }

    public static bool ApplyNumericTransform(
        LaserDocument doc,
        IReadOnlyCollection<Guid> selectedIds,
        AnchorPoint anchor,
        double targetX,
        double targetY,
        double targetW,
        double targetH,
        UndoRedoManager undo)
    {
        var selected = SelectionQueryHelper.GetSelectedShapes(doc, selectedIds);
        if (selected.Count == 0) return false;

        targetW = Math.Max(0.1, targetW);
        targetH = Math.Max(0.1, targetH);

        var curBounds = SelectionQueryHelper.GetSelectionBounds(doc, selectedIds);
        if (curBounds.IsEmpty) return false;

        undo.PushCheckpoint("Numeric Transform", doc);

        if (Math.Abs(targetW - curBounds.Width) > 1e-3 || Math.Abs(targetH - curBounds.Height) > 1e-3)
        {
            if (selected.Count == 1)
            {
                selected[0].ScaleAroundAnchor(anchor, targetW, targetH);
            }
            else
            {
                var anchorPt = curBounds.GetAnchorPoint(anchor);
                double sx = targetW / Math.Max(curBounds.Width, 1e-4);
                double sy = targetH / Math.Max(curBounds.Height, 1e-4);
                var scaleMat = Matrix2D.CreateScale(sx, sy, anchorPt.X, anchorPt.Y);
                foreach (var s in selected)
                {
                    s.Transform = Matrix2D.Multiply(scaleMat, s.Transform);
                }
            }
        }

        var newBounds = SelectionQueryHelper.GetSelectionBounds(doc, selectedIds);
        var curAnchor = newBounds.GetAnchorPoint(anchor);
        double dx = targetX - curAnchor.X;
        double dy = targetY - curAnchor.Y;
        if (Math.Abs(dx) > 1e-4 || Math.Abs(dy) > 1e-4)
        {
            foreach (var s in selected)
            {
                s.TranslateWorld(dx, dy);
            }
        }

        return true;
    }

    public static bool ApplyNumericRotation(
        LaserDocument doc,
        IReadOnlyCollection<Guid> selectedIds,
        double targetDeg,
        UndoRedoManager undo)
    {
        var selected = SelectionQueryHelper.GetSelectedShapes(doc, selectedIds);
        if (selected.Count == 0) return false;

        undo.PushCheckpoint("Rotate", doc);
        if (selected.Count == 1)
        {
            double currentDeg = selected[0].Transform.GetRotationDegrees();
            selected[0].RotateAroundCenter(targetDeg - currentDeg);
        }
        else
        {
            var center = SelectionQueryHelper.GetSelectionBounds(doc, selectedIds).Center;
            var rot = Matrix2D.CreateRotationDegrees(targetDeg, center.X, center.Y);
            foreach (var s in selected)
            {
                s.Transform = Matrix2D.Multiply(rot, s.Transform);
            }
        }
        return true;
    }

    public static bool ApplyCornerRadius(
        LaserDocument doc,
        IReadOnlyCollection<Guid> selectedIds,
        double radius,
        UndoRedoManager undo)
    {
        var selected = SelectionQueryHelper.GetSelectedShapes(doc, selectedIds);
        if (selected.Count != 1 || selected[0] is not RectangleShape rect) return false;

        undo.PushCheckpoint("Corner Radius", doc);
        rect.CornerRadius = Math.Clamp(radius, 0, Math.Min(rect.LocalWidth, rect.LocalHeight) * 0.5);
        return true;
    }
}
