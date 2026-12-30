using System.Windows;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Controls;

internal sealed class CanvasInteractionController
{
    internal enum DragMode { None, Pan, MoveShapes, ResizeHandle, RotateHandle, Marquee, DrawShape }
    private enum PendingRightClickTarget { None, Shape, MultiSelectionBounds }

    private readonly CanvasViewport _viewport;
    private readonly DocumentHitTester _hitTester;
    private readonly CanvasTransformSession _transformSession = new();

    private DragMode _dragMode = DragMode.None;
    private Point _lastMousePx;
    private Point2D _dragStartWorld;
    private Point2D _dragCurrentWorld;
    private bool _spacePanDown;
    private bool _marqueeShift;
    private bool _pendingTextClick;
    private Point _pendingPressPx;
    private Point2D _pendingPressWorld;
    private ShapeItem? _pendingShape;
    private bool _pendingShapeShift;
    private PendingRightClickTarget _pendingRightClickTarget = PendingRightClickTarget.None;
    private Guid? _pendingRightClickShapeId;

    public DragMode CurrentDragMode => _dragMode;
    public bool SpacePanDown { get => _spacePanDown; set => _spacePanDown = value; }
    public bool IsInteractiveDragActive =>
        _dragMode is DragMode.MoveShapes or DragMode.ResizeHandle or DragMode.RotateHandle;

    public CanvasInteractionController(CanvasViewport viewport, DocumentHitTester hitTester)
    {
        _viewport = viewport;
        _hitTester = hitTester;
    }

    public bool TryBeginPan(Point px)
    {
        ClearPendingClickStates();
        _lastMousePx = px;
        _dragMode = DragMode.Pan;
        return true;
    }

    public CanvasCursorKind HandleLeftMouseDown(
        Point px,
        Point2D world,
        bool shift,
        CanvasTool activeTool,
        LaserDocument document,
        SelectionState selection,
        out bool shouldCapture,
        out bool shouldInvalidate)
    {
        ClearPendingClickStates();
        _lastMousePx = px;
        shouldCapture = true;
        shouldInvalidate = false;

        if (activeTool == CanvasTool.Text)
        {
            _pendingTextClick = true;
            _pendingPressPx = px;
            return CanvasCursorKind.Cross;
        }

        if (activeTool is CanvasTool.Line or CanvasTool.Rectangle or CanvasTool.RoundedRectangle or CanvasTool.Ellipse)
        {
            _dragMode = DragMode.DrawShape;
            _dragStartWorld = _viewport.SnapIfEnabled(world);
            _dragCurrentWorld = _dragStartWorld;
            shouldInvalidate = true;
            return CanvasCursorKind.Cross;
        }

        var selBounds = selection.GetSelectionBounds(document);
        if (!selBounds.IsEmpty)
        {
            var rotHandlePx = CanvasRenderer.GetRotateHandleScreenPos(_viewport, selBounds);
            if (Distance(px, rotHandlePx) <= 9.0)
            {
                BeginMutationDrag("Rotate", selBounds, document, selection);
                _dragMode = DragMode.RotateHandle;
                _transformSession.StartWorld = world;
                return CanvasCursorKind.SizeAll;
            }

            int handleIdx = HitTestResizeHandle(px, selBounds);
            if (handleIdx >= 0)
            {
                BeginMutationDrag("Resize", selBounds, document, selection);
                _dragMode = DragMode.ResizeHandle;
                _transformSession.ActiveHandleIndex = handleIdx;
                _transformSession.StartWorld = world;
                return GetResizeHandleCursor(handleIdx);
            }
        }

        var hit = HitTestShape(document, world);
        if (hit != null)
        {
            _pendingShape = hit;
            _pendingShapeShift = shift;
            _pendingPressPx = px;
            _pendingPressWorld = world;
            return CanvasCursorKind.Arrow;
        }

        _marqueeShift = shift;
        _dragMode = DragMode.Marquee;
        _dragStartWorld = world;
        _dragCurrentWorld = world;
        shouldInvalidate = true;
        return CanvasCursorKind.Arrow;
    }

    public void HandleMouseMove(
        Point px,
        Point2D world,
        bool shift,
        CanvasTool activeTool,
        LaserDocument document,
        SelectionState selection,
        out bool shouldInvalidate,
        out CanvasCursorKind? newCursor,
        out InteractiveTransformPreview? preview)
    {
        shouldInvalidate = false;
        newCursor = null;
        preview = null;

        if (_dragMode == DragMode.None)
        {
            if (_pendingShape != null &&
                !_pendingShapeShift &&
                !_pendingShape.IsLocked &&
                ExceedsDragThreshold(_pendingPressPx, px))
            {
                var shape = _pendingShape;
                var startWorld = _pendingPressWorld;
                ClearPendingShapeState();

                if (!selection.SelectedIds.Contains(shape.Id))
                {
                    selection.SelectSingle(shape.Id);
                }

                BeginMutationDrag("Move", selection.GetSelectionBounds(document), document, selection);
                _dragMode = DragMode.MoveShapes;
                _transformSession.StartWorld = startWorld;
                _dragCurrentWorld = world;
                newCursor = CanvasCursorKind.SizeAll;
                preview = _transformSession.ApplyMove(world, _viewport.SnapToGrid, _viewport.GridSpacingMm);
                shouldInvalidate = true;
                return;
            }

            if (!HasPendingClickState())
            {
                newCursor = ResolveHoverCursor(px, world, activeTool, document, selection);
            }
            return;
        }

        switch (_dragMode)
        {
            case DragMode.Pan:
                _viewport.PanBy(px.X - _lastMousePx.X, px.Y - _lastMousePx.Y);
                _lastMousePx = px;
                shouldInvalidate = true;
                break;

            case DragMode.DrawShape:
            case DragMode.Marquee:
                _dragCurrentWorld = _dragMode == DragMode.DrawShape ? _viewport.SnapIfEnabled(world) : world;
                shouldInvalidate = true;
                break;

            case DragMode.MoveShapes:
                preview = _transformSession.ApplyMove(world, _viewport.SnapToGrid, _viewport.GridSpacingMm);
                shouldInvalidate = true;
                break;

            case DragMode.ResizeHandle:
                preview = _transformSession.ApplyResize(_viewport.SnapIfEnabled(world), shift);
                shouldInvalidate = true;
                break;

            case DragMode.RotateHandle:
                preview = _transformSession.ApplyRotate(world, shift);
                shouldInvalidate = true;
                break;
        }
    }

    public bool HandlePointerUp(
        Point upPx,
        Point2D upWorld,
        bool isInsideCanvas,
        CanvasTool activeTool,
        Guid activeLayerId,
        bool shiftPressed,
        LaserDocument document,
        SelectionState selection,
        Action<string>? aboutToMutate,
        Action? documentMutated,
        Action<Point2D>? textToolRequested,
        Action<CanvasTool>? toolCompleted,
        out bool shouldReleaseCapture,
        out bool shouldInvalidate,
        out CanvasCursorKind? newCursor)
    {
        shouldReleaseCapture = false;
        shouldInvalidate = false;
        newCursor = null;

        if (_pendingTextClick)
        {
            var pressPx = _pendingPressPx;
            ClearPendingTextState();
            shouldReleaseCapture = true;

            if (activeTool == CanvasTool.Text && isInsideCanvas && !ExceedsDragThreshold(pressPx, upPx))
            {
                textToolRequested?.Invoke(_viewport.SnapIfEnabled(upWorld));
            }

            newCursor = ResolveHoverCursor(upPx, upWorld, activeTool, document, selection);
            shouldInvalidate = true;
            return true;
        }

        if (_pendingShape != null)
        {
            var pendingShape = _pendingShape;
            bool pendingShift = _pendingShapeShift;
            ClearPendingShapeState();
            shouldReleaseCapture = true;

            if (isInsideCanvas && HitTestShape(document, upWorld)?.Id == pendingShape.Id)
            {
                if (pendingShift) selection.Toggle(pendingShape.Id);
                else selection.SelectSingle(pendingShape.Id);
            }

            newCursor = ResolveHoverCursor(upPx, upWorld, activeTool, document, selection);
            shouldInvalidate = true;
            return true;
        }

        if (_dragMode == DragMode.None) return false;

        var mode = _dragMode;
        bool marqueeShift = _marqueeShift;
        _dragMode = DragMode.None;
        _marqueeShift = false;
        shouldReleaseCapture = true;

        if (mode == DragMode.DrawShape)
        {
            var created = CanvasShapeFactory.CreateDrawnShape(activeTool, activeLayerId, _dragStartWorld, _dragCurrentWorld, shiftPressed);
            if (created != null)
            {
                aboutToMutate?.Invoke($"Draw {created.Name}");
                document.Shapes.Add(created);
                selection.SelectSingle(created.Id);
                documentMutated?.Invoke();
                toolCompleted?.Invoke(activeTool);
            }
        }
        else if (mode == DragMode.Marquee)
        {
            ApplyMarqueeSelection(document, selection, marqueeShift, isInsideCanvas);
        }
        else if (mode is DragMode.MoveShapes or DragMode.ResizeHandle or DragMode.RotateHandle)
        {
            if (_transformSession.Commit(aboutToMutate))
            {
                documentMutated?.Invoke();
            }
        }
        else
        {
            _transformSession.Reset();
        }

        newCursor = ResolveHoverCursor(upPx, upWorld, activeTool, document, selection);
        shouldInvalidate = true;
        return true;
    }

    public bool HandleRightMouseDown(Point2D world, LaserDocument document, SelectionState selection)
    {
        ClearPendingRightClickState();
        if (_dragMode != DragMode.None) return false;

        var hit = HitTestShape(document, world);
        if (hit != null)
        {
            _pendingRightClickTarget = PendingRightClickTarget.Shape;
            _pendingRightClickShapeId = hit.Id;
            return true;
        }

        var selBounds = selection.GetSelectionBounds(document);
        if (selection.SelectedIds.Count > 1 && !selBounds.IsEmpty && selBounds.Contains(world))
        {
            _pendingRightClickTarget = PendingRightClickTarget.MultiSelectionBounds;
            return true;
        }

        return false;
    }

    public bool HandleRightMouseUp(Point2D world, bool isInsideCanvas, LaserDocument document, SelectionState selection, out bool selectionChanged)
    {
        selectionChanged = false;
        var pendingTarget = _pendingRightClickTarget;
        var pendingShapeId = _pendingRightClickShapeId;
        ClearPendingRightClickState();

        if (_dragMode != DragMode.None || !isInsideCanvas || pendingTarget == PendingRightClickTarget.None)
        {
            return false;
        }

        if (!MatchesPendingRightClickTarget(document, selection, world, pendingTarget, pendingShapeId))
        {
            return false;
        }

        var hit = HitTestShape(document, world);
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

    public InteractiveTransformPreview? CancelActiveDrag(bool notifyTransformBar, out bool shouldInvalidate)
    {
        bool hadPendingClicks = HasPendingClickState();
        ClearPendingClickStates();

        if (_dragMode == DragMode.None)
        {
            shouldInvalidate = hadPendingClicks;
            return null;
        }

        bool wasMutationDrag = IsInteractiveDragActive;
        _dragMode = DragMode.None;
        _marqueeShift = false;
        shouldInvalidate = true;
        return _transformSession.Cancel(notifyTransformBar, wasMutationDrag);
    }

    public CanvasCursorKind ResolveHoverCursor(Point px, Point2D world, CanvasTool activeTool, LaserDocument document, SelectionState selection)
    {
        if (_spacePanDown || activeTool == CanvasTool.Pan) return CanvasCursorKind.SizeAll;
        if (activeTool is CanvasTool.Line or CanvasTool.Rectangle or CanvasTool.RoundedRectangle or CanvasTool.Ellipse or CanvasTool.Text)
            return CanvasCursorKind.Cross;

        var selectionSummary = selection.GetSelectionSummary(document);
        var selBounds = selectionSummary.Bounds;
        if (!selBounds.IsEmpty)
        {
            var rotHandlePx = CanvasRenderer.GetRotateHandleScreenPos(_viewport, selBounds);
            if (Distance(px, rotHandlePx) <= 9.0) return CanvasCursorKind.SizeAll;

            int handleIdx = HitTestResizeHandle(px, selBounds);
            if (handleIdx >= 0) return GetResizeHandleCursor(handleIdx);
        }

        var hit = HitTestShape(document, world);
        if (hit is { IsLocked: false }) return CanvasCursorKind.SizeAll;
        if (selectionSummary.HasUnlockedShape && !selBounds.IsEmpty && selBounds.Contains(world)) return CanvasCursorKind.SizeAll;
        return CanvasCursorKind.Arrow;
    }

    public CanvasCursorKind ResolveIdleToolCursor(CanvasTool activeTool) =>
        _spacePanDown || activeTool == CanvasTool.Pan
            ? CanvasCursorKind.SizeAll
            : activeTool is CanvasTool.Line or CanvasTool.Rectangle or CanvasTool.RoundedRectangle or CanvasTool.Ellipse or CanvasTool.Text
                ? CanvasCursorKind.Cross
                : CanvasCursorKind.Arrow;

    public bool HasPendingClickState() =>
        _pendingTextClick || _pendingShape != null || _pendingRightClickTarget != PendingRightClickTarget.None;

    public ShapeItem? HitTestShape(LaserDocument document, Point2D world) =>
        _hitTester.HitTestShape(document, world, Math.Max(1.5, 6.0 / _viewport.Zoom));

    public List<Guid> CollectMarqueeHits(LaserDocument document, Rect2D box)
    {
        var hits = new List<Guid>();
        _hitTester.CollectShapesInMarquee(document, box, hits);
        return hits;
    }

    public void BeginMoveDrag(Point2D startWorld, LaserDocument document, SelectionState selection)
    {
        BeginMutationDrag("Move", selection.GetSelectionBounds(document), document, selection);
        _dragMode = DragMode.MoveShapes;
        _transformSession.StartWorld = startWorld;
        _dragCurrentWorld = startWorld;
    }

    public void BeginResizeDrag(int handleIndex, Point2D startWorld, LaserDocument document, SelectionState selection)
    {
        BeginMutationDrag("Resize", selection.GetSelectionBounds(document), document, selection);
        _dragMode = DragMode.ResizeHandle;
        _transformSession.ActiveHandleIndex = handleIndex;
        _transformSession.StartWorld = startWorld;
    }

    public void BeginRotateDrag(Point2D startWorld, LaserDocument document, SelectionState selection)
    {
        BeginMutationDrag("Rotate", selection.GetSelectionBounds(document), document, selection);
        _dragMode = DragMode.RotateHandle;
        _transformSession.StartWorld = startWorld;
    }

    public InteractiveTransformPreview? ApplyMoveDrag(Point2D world) =>
        _transformSession.ApplyMove(world, _viewport.SnapToGrid, _viewport.GridSpacingMm);

    public InteractiveTransformPreview? ApplyResizeDrag(Point2D world, bool preserveAspect) =>
        _transformSession.ApplyResize(_viewport.SnapIfEnabled(world), preserveAspect);

    public InteractiveTransformPreview? ApplyRotateDrag(Point2D world, bool snapTo15Deg) =>
        _transformSession.ApplyRotate(world, snapTo15Deg);

    public bool CommitMutationDrag(Action<string>? aboutToMutate)
    {
        _dragMode = DragMode.None;
        _marqueeShift = false;
        return _transformSession.Commit(aboutToMutate);
    }

    public (Rect2D SelectionBounds, Matrix2D? DragDelta, Point2D DragStartWorld, Point2D DragCurrentWorld) GetRenderOverlayState(
        LaserDocument document,
        SelectionState selection)
    {
        bool isMutationDrag = IsInteractiveDragActive;
        Rect2D selectionBounds = isMutationDrag ? _transformSession.PreviewBounds : selection.GetSelectionBounds(document);
        Matrix2D? dragDelta = isMutationDrag && !_transformSession.IsLiveSizedResize && _transformSession.DeltaMatrix != Matrix2D.Identity
            ? _transformSession.DeltaMatrix
            : null;
        return (selectionBounds, dragDelta, _dragStartWorld, _dragCurrentWorld);
    }

    private void BeginMutationDrag(string label, Rect2D bounds, LaserDocument document, SelectionState selection) =>
        _transformSession.Begin(label, bounds, document, selection);

    private void ApplyMarqueeSelection(LaserDocument document, SelectionState selection, bool marqueeShift, bool isInsideCanvas)
    {
        var box = Rect2D.FromMinMax(
            Math.Min(_dragStartWorld.X, _dragCurrentWorld.X),
            Math.Min(_dragStartWorld.Y, _dragCurrentWorld.Y),
            Math.Max(_dragStartWorld.X, _dragCurrentWorld.X),
            Math.Max(_dragStartWorld.Y, _dragCurrentWorld.Y));

        if (box.Width > 0.5 || box.Height > 0.5)
        {
            var hits = CollectMarqueeHits(document, box);
            if (hits.Count > 0)
            {
                if (marqueeShift) selection.AddRange(hits);
                else selection.SetSelection(hits);
            }
            else if (!marqueeShift && isInsideCanvas)
            {
                selection.Clear();
            }
        }
        else if (!marqueeShift && isInsideCanvas)
        {
            selection.Clear();
        }
    }

    private bool MatchesPendingRightClickTarget(LaserDocument document, SelectionState selection, Point2D world, PendingRightClickTarget pendingTarget, Guid? pendingShapeId)
    {
        if (pendingTarget == PendingRightClickTarget.Shape)
        {
            var hit = HitTestShape(document, world);
            return hit != null && hit.Id == pendingShapeId;
        }

        if (pendingTarget == PendingRightClickTarget.MultiSelectionBounds)
        {
            if (HitTestShape(document, world) != null) return false;
            var selBounds = selection.GetSelectionBounds(document);
            return selection.SelectedIds.Count > 1 && !selBounds.IsEmpty && selBounds.Contains(world);
        }

        return false;
    }

    private void ClearPendingTextState() => _pendingTextClick = false;

    private void ClearPendingShapeState()
    {
        _pendingShape = null;
        _pendingShapeShift = false;
    }

    private void ClearPendingRightClickState()
    {
        _pendingRightClickTarget = PendingRightClickTarget.None;
        _pendingRightClickShapeId = null;
    }

    private void ClearPendingClickStates()
    {
        ClearPendingTextState();
        ClearPendingShapeState();
        ClearPendingRightClickState();
    }

    private int HitTestResizeHandle(Point px, Rect2D bounds)
    {
        Span<Point> handles = stackalloc Point[8];
        CanvasRenderer.WriteResizeHandleScreenPositions(_viewport, bounds, handles);
        for (int i = 0; i < handles.Length; i++)
        {
            if (Distance(px, handles[i]) <= 8.0) return i;
        }
        return -1;
    }

    private static CanvasCursorKind GetResizeHandleCursor(int handleIndex) => handleIndex switch
    {
        0 or 7 => CanvasCursorKind.SizeNESW,
        2 or 5 => CanvasCursorKind.SizeNWSE,
        1 or 6 => CanvasCursorKind.SizeNS,
        3 or 4 => CanvasCursorKind.SizeWE,
        _ => CanvasCursorKind.Arrow
    };

    private static bool ExceedsDragThreshold(Point startPx, Point currentPx) =>
        Math.Abs(currentPx.X - startPx.X) >= SystemParameters.MinimumHorizontalDragDistance ||
        Math.Abs(currentPx.Y - startPx.Y) >= SystemParameters.MinimumVerticalDragDistance;

    private static double Distance(Point a, Point b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
