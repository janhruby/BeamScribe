using BeamScribe.App.ViewModels;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Controls;

internal sealed class CanvasTransformSession
{
    private readonly List<ShapeItem> _draggedShapes = new();
    private readonly List<Matrix2D> _dragStartTransforms = new();
    private (double W, double H) _dragStartSingleSize;
    private double? _dragStartSingleCornerRadius;
    private double _dragStartSingleRotationDeg;
    private string? _pendingUndoLabel;

    public Rect2D StartBounds { get; private set; } = Rect2D.Empty;
    public Rect2D PreviewBounds { get; private set; } = Rect2D.Empty;
    public Matrix2D DeltaMatrix { get; private set; } = Matrix2D.Identity;
    public Point2D StartWorld { get; set; }
    public int ActiveHandleIndex { get; set; } = -1;
    public bool MovedPastThreshold { get; private set; }
    public bool IsLiveSizedResize { get; private set; }

    public void Begin(string label, Rect2D bounds, LaserDocument document, SelectionState selection)
    {
        _pendingUndoLabel = label;
        MovedPastThreshold = false;
        IsLiveSizedResize = false;
        StartBounds = bounds;
        PreviewBounds = bounds;
        DeltaMatrix = Matrix2D.Identity;
        _draggedShapes.Clear();
        _dragStartTransforms.Clear();
        _dragStartSingleSize = default;
        _dragStartSingleCornerRadius = null;
        _dragStartSingleRotationDeg = 0.0;

        foreach (var s in selection.GetSelectedShapes(document))
        {
            _draggedShapes.Add(s);
            _dragStartTransforms.Add(s.Transform);
        }

        if (_draggedShapes.Count == 1)
        {
            var single = _draggedShapes[0];
            _dragStartSingleRotationDeg = _dragStartTransforms[0].GetRotationDegrees();
            if (single is SizedShape sized)
            {
                _dragStartSingleSize = (sized.LocalWidth, sized.LocalHeight);
            }
            if (single is RectangleShape rect)
            {
                _dragStartSingleCornerRadius = rect.CornerRadius;
            }
        }
    }

    public InteractiveTransformPreview? ApplyMove(Point2D world, bool snapToGrid, double gridSpacingMm)
    {
        if (_draggedShapes.Count == 0) return null;

        double dx = world.X - StartWorld.X;
        double dy = world.Y - StartWorld.Y;
        if (snapToGrid && gridSpacingMm > 0)
        {
            double targetMinX = Math.Round((StartBounds.MinX + dx) / gridSpacingMm) * gridSpacingMm;
            double targetMinY = Math.Round((StartBounds.MinY + dy) / gridSpacingMm) * gridSpacingMm;
            dx = targetMinX - StartBounds.MinX;
            dy = targetMinY - StartBounds.MinY;
        }

        if (Math.Abs(dx) > 1e-3 || Math.Abs(dy) > 1e-3)
        {
            MovedPastThreshold = true;
        }

        IsLiveSizedResize = false;
        DeltaMatrix = Matrix2D.CreateTranslation(dx, dy);
        PreviewBounds = StartBounds.IsEmpty
            ? Rect2D.Empty
            : new Rect2D(StartBounds.X + dx, StartBounds.Y + dy, StartBounds.Width, StartBounds.Height);

        if (!MovedPastThreshold) return null;
        return BuildPreview(
            PreviewBounds,
            _draggedShapes.Count == 1 ? _dragStartSingleRotationDeg : null,
            _draggedShapes.Count == 1 ? _dragStartSingleCornerRadius : null);
    }

    public InteractiveTransformPreview? ApplyRotate(Point2D world, bool snapTo15Deg)
    {
        if (_draggedShapes.Count == 0) return null;

        var c = StartBounds.Center;
        double a0 = Math.Atan2(StartWorld.Y - c.Y, StartWorld.X - c.X);
        double a1 = Math.Atan2(world.Y - c.Y, world.X - c.X);
        double deg = (a1 - a0) * 180.0 / Math.PI;
        if (snapTo15Deg)
        {
            deg = Math.Round(deg / 15.0) * 15.0;
        }

        if (Math.Abs(deg) > 1e-2)
        {
            MovedPastThreshold = true;
        }

        IsLiveSizedResize = false;
        DeltaMatrix = Matrix2D.CreateRotationDegrees(deg, c.X, c.Y);
        PreviewBounds = DeltaMatrix.TransformBounds(StartBounds);

        if (!MovedPastThreshold) return null;
        double? singleRot = _draggedShapes.Count == 1
            ? Matrix2D.Multiply(DeltaMatrix, _dragStartTransforms[0]).GetRotationDegrees()
            : null;
        return BuildPreview(
            PreviewBounds,
            singleRot,
            _draggedShapes.Count == 1 ? _dragStartSingleCornerRadius : null);
    }

    public InteractiveTransformPreview? ApplyResize(Point2D snappedWorld, bool preserveAspect)
    {
        if (_draggedShapes.Count == 0) return null;

        double minX = StartBounds.MinX;
        double minY = StartBounds.MinY;
        double maxX = StartBounds.MaxX;
        double maxY = StartBounds.MaxY;

        bool adjLeft = ActiveHandleIndex is 0 or 3 or 5;
        bool adjRight = ActiveHandleIndex is 2 or 4 or 7;
        bool adjBottom = ActiveHandleIndex is 0 or 1 or 2;
        bool adjTop = ActiveHandleIndex is 5 or 6 or 7;

        if (adjLeft) minX = Math.Min(snappedWorld.X, maxX - 0.5);
        if (adjRight) maxX = Math.Max(snappedWorld.X, minX + 0.5);
        if (adjBottom) minY = Math.Min(snappedWorld.Y, maxY - 0.5);
        if (adjTop) maxY = Math.Max(snappedWorld.Y, minY + 0.5);

        double newW = Math.Max(0.5, maxX - minX);
        double newH = Math.Max(0.5, maxY - minY);
        double oldW = Math.Max(0.5, StartBounds.Width);
        double oldH = Math.Max(0.5, StartBounds.Height);

        double sx = newW / oldW;
        double sy = newH / oldH;

        if (preserveAspect)
        {
            double uni = (adjLeft || adjRight) && !(adjBottom || adjTop) ? sx
                       : (adjBottom || adjTop) && !(adjLeft || adjRight) ? sy
                       : Math.Max(sx, sy);
            sx = uni;
            sy = uni;
        }

        if (Math.Abs(sx - 1.0) > 1e-4 || Math.Abs(sy - 1.0) > 1e-4)
        {
            MovedPastThreshold = true;
        }

        double anchorX = adjLeft ? StartBounds.MaxX : StartBounds.MinX;
        double anchorY = adjBottom ? StartBounds.MaxY : StartBounds.MinY;
        if (!adjLeft && !adjRight) anchorX = StartBounds.Center.X;
        if (!adjBottom && !adjTop) anchorY = StartBounds.Center.Y;

        var scaleMat = Matrix2D.CreateScale(sx, sy, anchorX, anchorY);

        if (_draggedShapes.Count == 1 && _dragStartTransforms[0].IsAxisAlignedNoRotation() && _draggedShapes[0] is SizedShape sized)
        {
            IsLiveSizedResize = true;
            DeltaMatrix = Matrix2D.Identity;
            sized.ResizeAxisAligned(_dragStartSingleSize.W * sx, _dragStartSingleSize.H * sy, _dragStartTransforms[0], scaleMat);
            PreviewBounds = sized.GetWorldBounds();

            if (!MovedPastThreshold) return null;
            double? liveCornerRadius = sized is RectangleShape rect ? rect.CornerRadius : null;
            return BuildPreview(PreviewBounds, sized.Transform.GetRotationDegrees(), liveCornerRadius);
        }

        IsLiveSizedResize = false;
        DeltaMatrix = scaleMat;
        PreviewBounds = scaleMat.TransformBounds(StartBounds);

        if (!MovedPastThreshold) return null;
        double? singleRot = _draggedShapes.Count == 1
            ? Matrix2D.Multiply(scaleMat, _dragStartTransforms[0]).GetRotationDegrees()
            : null;
        return BuildPreview(
            PreviewBounds,
            singleRot,
            _draggedShapes.Count == 1 ? _dragStartSingleCornerRadius : null);
    }

    public bool Commit(Action<string>? aboutToMutate)
    {
        bool shouldCommit = MovedPastThreshold && _draggedShapes.Count > 0;
        string? undoLabel = _pendingUndoLabel;

        if (shouldCommit)
        {
            if (IsLiveSizedResize && _draggedShapes.Count == 1 && _draggedShapes[0] is SizedShape sized)
            {
                double finalW = sized.LocalWidth;
                double finalH = sized.LocalHeight;
                Matrix2D finalTransform = sized.Transform;
                double? finalCornerRadius = sized is RectangleShape rectFinal ? rectFinal.CornerRadius : null;

                RestoreLiveSizedShape(sized);
                if (undoLabel != null)
                {
                    aboutToMutate?.Invoke(undoLabel);
                }

                sized.LocalWidth = finalW;
                sized.LocalHeight = finalH;
                if (sized is RectangleShape rectRestore && finalCornerRadius.HasValue)
                {
                    rectRestore.CornerRadius = finalCornerRadius.Value;
                }
                sized.Transform = finalTransform;
            }
            else
            {
                if (undoLabel != null)
                {
                    aboutToMutate?.Invoke(undoLabel);
                }

                Matrix2D delta = DeltaMatrix;
                for (int i = 0; i < _draggedShapes.Count; i++)
                {
                    _draggedShapes[i].Transform = Matrix2D.Multiply(delta, _dragStartTransforms[i]);
                }
            }
        }

        Reset();
        return shouldCommit;
    }

    public InteractiveTransformPreview? Cancel(bool notifyTransformBar, bool wasMutationDrag)
    {
        InteractiveTransformPreview? restorePreview = null;

        if (IsLiveSizedResize && _draggedShapes.Count == 1 && _draggedShapes[0] is SizedShape sized)
        {
            RestoreLiveSizedShape(sized);
        }

        if (notifyTransformBar && wasMutationDrag && MovedPastThreshold && _draggedShapes.Count > 0)
        {
            restorePreview = BuildPreview(
                StartBounds,
                _draggedShapes.Count == 1 ? _dragStartSingleRotationDeg : null,
                _draggedShapes.Count == 1 ? _dragStartSingleCornerRadius : null);
        }

        Reset();
        return restorePreview;
    }

    public void Reset()
    {
        ActiveHandleIndex = -1;
        _pendingUndoLabel = null;
        MovedPastThreshold = false;
        IsLiveSizedResize = false;
        StartBounds = Rect2D.Empty;
        PreviewBounds = Rect2D.Empty;
        DeltaMatrix = Matrix2D.Identity;
        _draggedShapes.Clear();
        _dragStartTransforms.Clear();
        _dragStartSingleSize = default;
        _dragStartSingleCornerRadius = null;
        _dragStartSingleRotationDeg = 0.0;
    }

    private void RestoreLiveSizedShape(SizedShape sized)
    {
        sized.LocalWidth = _dragStartSingleSize.W;
        sized.LocalHeight = _dragStartSingleSize.H;
        if (sized is RectangleShape rect && _dragStartSingleCornerRadius.HasValue)
        {
            rect.CornerRadius = _dragStartSingleCornerRadius.Value;
        }
        sized.Transform = _dragStartTransforms[0];
    }

    private InteractiveTransformPreview BuildPreview(Rect2D bounds, double? singleRotationDegrees, double? singleCornerRadius)
    {
        if (_draggedShapes.Count == 1)
        {
            return new InteractiveTransformPreview(
                bounds,
                1,
                _draggedShapes[0].Name,
                singleRotationDegrees,
                singleCornerRadius);
        }

        return new InteractiveTransformPreview(
            bounds,
            _draggedShapes.Count,
            SingleShapeName: null,
            SingleRotationDegrees: null,
            SingleCornerRadius: null);
    }
}
