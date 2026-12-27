using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;
using SkiaSharp.Views.Desktop;

namespace BeamScribe.App.Controls;

public enum CanvasTool
{
    Select,
    Line,
    Rectangle,
    RoundedRectangle,
    Ellipse,
    Text,
    Pan
}

public partial class LaserCanvasControl : UserControl
{
    private readonly CanvasViewport _viewport = new();
    private readonly DocumentHitTester _hitTester = new();
    private CanvasRenderer? _renderer = new();

    public LaserDocument Document { get; private set; } = LaserDocument.CreateDefault();
    public MachineProfile Machine { get; private set; } = new();
    public SelectionState Selection { get; private set; } = new();
    public Guid ActiveLayerId { get; set; }

    private CanvasTool _activeTool = CanvasTool.Select;
    public CanvasTool ActiveTool
    {
        get => _activeTool;
        set
        {
            if (_activeTool == value) return;
            _activeTool = value;
            UpdateCursorForIdleTool();
        }
    }
    public bool ShowGrid
    {
        get => _viewport.ShowGrid;
        set => _viewport.ShowGrid = value;
    }
    public bool SnapToGrid
    {
        get => _viewport.SnapToGrid;
        set => _viewport.SnapToGrid = value;
    }
    public double GridSpacingMm
    {
        get => _viewport.GridSpacingMm;
        set => _viewport.GridSpacingMm = value;
    }

    public bool ShowToolpathOverlay { get; set; }
    public ToolpathJob? ToolpathOverlay { get; set; }
    public Point2D? LaserHeadPosMm { get; set; }
    public bool LaserIsFiring { get; set; }

    private bool _initialFitDone;

    // Interaction state
    private enum DragMode { None, Pan, MoveShapes, ResizeHandle, RotateHandle, Marquee, DrawShape }
    private enum PendingRightClickTarget { None, Shape, MultiSelectionBounds }
    private DragMode _dragMode = DragMode.None;
    private Point _lastMousePx;
    private Point2D _dragStartWorld;
    private Point2D _dragCurrentWorld;
    private int _activeHandleIndex = -1;
    private Rect2D _dragStartBounds;
    private Rect2D _dragPreviewBounds;
    private Matrix2D _dragDeltaMatrix = Matrix2D.Identity;
    private readonly List<ShapeItem> _draggedShapes = new();
    private readonly List<Matrix2D> _dragStartTransforms = new();
    private (double W, double H) _dragStartSingleSize;
    private double? _dragStartSingleCornerRadius;
    private double _dragStartSingleRotationDeg;
    private bool _spacePanDown;
    private string? _pendingUndoLabel;
    private bool _dragMovedPastThreshold;
    private bool _isLiveSizedResize;
    private bool _marqueeShift;
    private bool _pendingTextClick;
    private Point _pendingPressPx;
    private Point2D _pendingPressWorld;
    private ShapeItem? _pendingShape;
    private bool _pendingShapeShift;
    private PendingRightClickTarget _pendingRightClickTarget = PendingRightClickTarget.None;
    private Guid? _pendingRightClickShapeId;

    public double ZoomPercent => _viewport.ZoomPercent;

    public event Action<string>? AboutToMutateDocument;
    public event Action<InteractiveTransformPreview>? InteractiveTransformChanged;
    public event Action? DocumentMutated;
    public event Action<Point2D>? CursorMovedMm;
    public event Action<double>? ZoomChanged;
    public event Action<Point2D>? TextToolRequested;
    public event Action<CanvasTool>? ToolCompleted;
    public event Action<LaserCanvasControl>? ShapeContextMenuRequested;

    public LaserCanvasControl()
    {
        InitializeComponent();
        KeyDown += OnControlKeyDown;
        KeyUp += OnControlKeyUp;
        Unloaded += (_, _) =>
        {
            _renderer?.Dispose();
            _renderer = null;
        };
        Loaded += (_, _) =>
        {
            _renderer ??= new CanvasRenderer();
        };
    }

    public void Bind(LaserDocument doc, MachineProfile machine, Guid activeLayerId, SelectionState? selection = null)
    {
        CancelActiveDrag(notifyTransformBar: false, invalidate: false);

        Document = doc;
        Machine = machine;
        ActiveLayerId = activeLayerId;
        if (selection != null) Selection = selection;

        if (!_initialFitDone && ActualWidth > 80 && ActualHeight > 80)
        {
            ZoomToFit();
            _initialFitDone = true;
        }
        InvalidateCanvas();
    }

    public void InvalidateCanvas() => SkCanvas.InvalidateVisual();

    public void ZoomToFit()
    {
        _viewport.ZoomToFit(SkCanvas.ActualWidth, SkCanvas.ActualHeight, Machine.WorkAreaWidthMm, Machine.WorkAreaHeightMm);
        ZoomChanged?.Invoke(_viewport.ZoomPercent);
        InvalidateCanvas();
    }

    private void OnCanvasSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_initialFitDone && ActualWidth > 80 && ActualHeight > 80)
        {
            ZoomToFit();
            _initialFitDone = true;
        }
        InvalidateCanvas();
    }

    private void OnControlKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && !_spacePanDown)
        {
            _spacePanDown = true;
            if (_dragMode == DragMode.None) UpdateCursorForCurrentMouse();
        }
    }

    private void OnControlKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && _spacePanDown)
        {
            _spacePanDown = false;
            if (_dragMode == DragMode.None) UpdateCursorForCurrentMouse();
        }
    }

    private void OnCanvasMouseWheel(object sender, MouseWheelEventArgs e)
    {
        _viewport.ZoomAtPoint(e.GetPosition(SkCanvas), e.Delta);
        ZoomChanged?.Invoke(_viewport.ZoomPercent);
        InvalidateCanvas();
    }

    private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
    {
        Focus();
        var px = e.GetPosition(SkCanvas);
        _lastMousePx = px;
        var world = _viewport.ScreenToWorld(px);

        if (e.ChangedButton == MouseButton.Middle ||
            (e.ChangedButton == MouseButton.Left && (_spacePanDown || ActiveTool == CanvasTool.Pan)))
        {
            ClearPendingClickStates();
            _dragMode = DragMode.Pan;
            SkCanvas.Cursor = Cursors.SizeAll;
            SkCanvas.CaptureMouse();
            return;
        }

        if (e.ChangedButton == MouseButton.Right)
        {
            if (HandleRightMouseDown(world))
            {
                SkCanvas.CaptureMouse();
                e.Handled = true;
            }
            return;
        }

        if (e.ChangedButton != MouseButton.Left) return;

        HandleLeftMouseDown(px, world, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
    }

    internal void HandleLeftMouseDown(Point px, Point2D world, bool shift = false)
    {
        ClearPendingClickStates();
        _lastMousePx = px;

        if (ActiveTool == CanvasTool.Text)
        {
            _pendingTextClick = true;
            _pendingPressPx = px;
            SkCanvas.CaptureMouse();
            return;
        }

        if (ActiveTool is CanvasTool.Line or CanvasTool.Rectangle or CanvasTool.RoundedRectangle or CanvasTool.Ellipse)
        {
            _dragMode = DragMode.DrawShape;
            _dragStartWorld = _viewport.SnapIfEnabled(world);
            _dragCurrentWorld = _dragStartWorld;
            SkCanvas.Cursor = Cursors.Cross;
            SkCanvas.CaptureMouse();
            InvalidateCanvas();
            return;
        }

        var selBounds = Selection.GetSelectionBounds(Document);
        if (!selBounds.IsEmpty)
        {
            var rotHandlePx = CanvasRenderer.GetRotateHandleScreenPos(_viewport, selBounds);
            if (Distance(px, rotHandlePx) <= 9.0)
            {
                BeginMutationDrag("Rotate", selBounds);
                _dragMode = DragMode.RotateHandle;
                _dragStartWorld = world;
                SkCanvas.Cursor = Cursors.SizeAll;
                SkCanvas.CaptureMouse();
                return;
            }

            int handleIdx = HitTestResizeHandle(px, selBounds);
            if (handleIdx >= 0)
            {
                BeginMutationDrag("Resize", selBounds);
                _dragMode = DragMode.ResizeHandle;
                _activeHandleIndex = handleIdx;
                _dragStartWorld = world;
                SkCanvas.Cursor = GetResizeHandleCursor(handleIdx);
                SkCanvas.CaptureMouse();
                return;
            }
        }

        ShapeItem? hit = HitTestShape(world);
        if (hit != null)
        {
            _pendingShape = hit;
            _pendingShapeShift = shift;
            _pendingPressPx = px;
            _pendingPressWorld = world;
            SkCanvas.CaptureMouse();
            return;
        }

        _marqueeShift = shift;
        _dragMode = DragMode.Marquee;
        _dragStartWorld = world;
        _dragCurrentWorld = world;
        SkCanvas.CaptureMouse();
        InvalidateCanvas();
    }

    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        var px = e.GetPosition(SkCanvas);
        var world = _viewport.ScreenToWorld(px);
        HandleMouseMove(px, world, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
    }

    internal void HandleMouseMove(Point px, Point2D world, bool shift = false)
    {
        CursorMovedMm?.Invoke(world);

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

                if (!Selection.SelectedIds.Contains(shape.Id))
                {
                    Selection.SelectSingle(shape.Id);
                }

                BeginMutationDrag("Move", Selection.GetSelectionBounds(Document));
                _dragMode = DragMode.MoveShapes;
                _dragStartWorld = startWorld;
                _dragCurrentWorld = world;
                SkCanvas.Cursor = Cursors.SizeAll;
                ApplyMoveDrag(world);
                InvalidateCanvas();
                return;
            }

            if (!HasPendingClickState())
            {
                UpdateHoverCursor(px, world);
            }
            return;
        }

        switch (_dragMode)
        {
            case DragMode.Pan:
                _viewport.PanBy(px.X - _lastMousePx.X, px.Y - _lastMousePx.Y);
                _lastMousePx = px;
                InvalidateCanvas();
                break;

            case DragMode.DrawShape:
            case DragMode.Marquee:
                _dragCurrentWorld = _dragMode == DragMode.DrawShape ? _viewport.SnapIfEnabled(world) : world;
                InvalidateCanvas();
                break;

            case DragMode.MoveShapes:
                {
                    ApplyMoveDrag(world);
                    InvalidateCanvas();
                    break;
                }

            case DragMode.ResizeHandle:
                {
                    ApplyResizeDrag(world, shift);
                    InvalidateCanvas();
                    break;
                }

            case DragMode.RotateHandle:
                {
                    ApplyRotateDrag(world, shift);
                    InvalidateCanvas();
                    break;
                }
        }
    }

    private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Right) return;

        var upPx = e.GetPosition(SkCanvas);
        var upWorld = _viewport.ScreenToWorld(upPx);
        HandlePointerUp(upPx, upWorld, IsPointInsideCanvas(upPx));
    }

    internal void HandlePointerUp(Point upPx, Point2D upWorld, bool isInsideCanvas = true)
    {
        if (_pendingTextClick)
        {
            var pressPx = _pendingPressPx;
            ClearPendingTextState();
            SkCanvas.ReleaseMouseCapture();

            if (ActiveTool == CanvasTool.Text &&
                isInsideCanvas &&
                !ExceedsDragThreshold(pressPx, upPx))
            {
                TextToolRequested?.Invoke(_viewport.SnapIfEnabled(upWorld));
            }

            UpdateHoverCursor(upPx, upWorld);
            InvalidateCanvas();
            return;
        }

        if (_pendingShape != null)
        {
            var pendingShape = _pendingShape;
            bool pendingShift = _pendingShapeShift;
            ClearPendingShapeState();
            SkCanvas.ReleaseMouseCapture();

            if (isInsideCanvas && HitTestShape(upWorld)?.Id == pendingShape.Id)
            {
                if (pendingShift)
                {
                    Selection.Toggle(pendingShape.Id);
                }
                else
                {
                    Selection.SelectSingle(pendingShape.Id);
                }
            }

            UpdateHoverCursor(upPx, upWorld);
            InvalidateCanvas();
            return;
        }

        if (_dragMode == DragMode.None) return;

        var mode = _dragMode;
        bool marqueeShift = _marqueeShift;
        _dragMode = DragMode.None;
        _marqueeShift = false;
        SkCanvas.ReleaseMouseCapture();

        if (mode == DragMode.DrawShape)
        {
            CommitDrawnShape();
        }
        else if (mode == DragMode.Marquee)
        {
            var box = Rect2D.FromMinMax(
                Math.Min(_dragStartWorld.X, _dragCurrentWorld.X),
                Math.Min(_dragStartWorld.Y, _dragCurrentWorld.Y),
                Math.Max(_dragStartWorld.X, _dragCurrentWorld.X),
                Math.Max(_dragStartWorld.Y, _dragCurrentWorld.Y));

            if (box.Width > 0.5 || box.Height > 0.5)
            {
                var hits = new List<Guid>();
                _hitTester.CollectShapesInMarquee(Document, box, hits);
                if (hits.Count > 0)
                {
                    if (marqueeShift)
                    {
                        Selection.AddRange(hits);
                    }
                    else
                    {
                        Selection.SetSelection(hits);
                    }
                }
                else if (!marqueeShift && isInsideCanvas)
                {
                    Selection.Clear();
                }
            }
            else if (!marqueeShift && isInsideCanvas)
            {
                Selection.Clear();
            }
        }
        else if (mode is DragMode.MoveShapes or DragMode.ResizeHandle or DragMode.RotateHandle)
        {
            CommitMutationDrag();
        }
        else
        {
            ClearDragState();
        }

        UpdateHoverCursor(upPx, upWorld);
        InvalidateCanvas();
    }

    private void OnCanvasLostMouseCapture(object sender, MouseEventArgs e)
    {
        CancelActiveDrag(notifyTransformBar: true, invalidate: true);
    }

    internal void HandleLostMouseCaptureForTest()
    {
        CancelActiveDrag(notifyTransformBar: true, invalidate: true);
    }

    private void OnCanvasMouseLeave(object sender, MouseEventArgs e)
    {
        if (_dragMode == DragMode.None && !HasPendingClickState())
        {
            SkCanvas.Cursor = Cursors.Arrow;
        }
    }

    private void OnCanvasMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode != DragMode.None) return;

        var px = e.GetPosition(SkCanvas);
        var world = _viewport.ScreenToWorld(px);
        if (HandleRightMouseUp(world, IsPointInsideCanvas(px)))
        {
            e.Handled = true;
        }
    }

    internal bool HandleRightMouseDown(Point2D world)
    {
        ClearPendingRightClickState();
        if (_dragMode != DragMode.None) return false;

        var hit = HitTestShape(world);
        if (hit != null)
        {
            _pendingRightClickTarget = PendingRightClickTarget.Shape;
            _pendingRightClickShapeId = hit.Id;
            return true;
        }

        var selBounds = Selection.GetSelectionBounds(Document);
        if (Selection.SelectedIds.Count > 1 && !selBounds.IsEmpty && selBounds.Contains(world))
        {
            _pendingRightClickTarget = PendingRightClickTarget.MultiSelectionBounds;
            return true;
        }

        return false;
    }

    internal bool HandleRightMouseUp(Point2D world, bool isInsideCanvas = true)
    {
        var pendingTarget = _pendingRightClickTarget;
        var pendingShapeId = _pendingRightClickShapeId;
        ClearPendingRightClickState();

        if (SkCanvas.IsMouseCaptured && _dragMode == DragMode.None && !HasPendingClickState())
        {
            SkCanvas.ReleaseMouseCapture();
        }

        if (_dragMode != DragMode.None || !isInsideCanvas || pendingTarget == PendingRightClickTarget.None)
        {
            return false;
        }

        if (!MatchesPendingRightClickTarget(world, pendingTarget, pendingShapeId))
        {
            return false;
        }

        if (TryPrepareRightClickSelection(world))
        {
            ShapeContextMenuRequested?.Invoke(this);
            return true;
        }

        return false;
    }

    private bool MatchesPendingRightClickTarget(Point2D world, PendingRightClickTarget pendingTarget, Guid? pendingShapeId)
    {
        if (pendingTarget == PendingRightClickTarget.Shape)
        {
            var hit = HitTestShape(world);
            return hit != null && hit.Id == pendingShapeId;
        }

        if (pendingTarget == PendingRightClickTarget.MultiSelectionBounds)
        {
            if (HitTestShape(world) != null)
            {
                return false;
            }

            var selBounds = Selection.GetSelectionBounds(Document);
            return Selection.SelectedIds.Count > 1 && !selBounds.IsEmpty && selBounds.Contains(world);
        }

        return false;
    }

    private bool TryPrepareRightClickSelection(Point2D world)
    {
        var hit = HitTestShape(world);
        if (hit != null)
        {
            if (!Selection.SelectedIds.Contains(hit.Id))
            {
                Selection.SelectSingle(hit.Id);
                InvalidateCanvas();
            }
            return true;
        }

        var selBounds = Selection.GetSelectionBounds(Document);
        return Selection.SelectedIds.Count > 1 && !selBounds.IsEmpty && selBounds.Contains(world);
    }

    private bool HasPendingClickState() =>
        _pendingTextClick ||
        _pendingShape != null ||
        _pendingRightClickTarget != PendingRightClickTarget.None;

    private void ClearPendingTextState()
    {
        _pendingTextClick = false;
    }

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

    private bool IsPointInsideCanvas(Point px)
    {
        double width = SkCanvas.ActualWidth;
        double height = SkCanvas.ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return px.X >= 0 && px.Y >= 0;
        }

        return px.X >= 0 && px.Y >= 0 && px.X <= width && px.Y <= height;
    }

    private static bool ExceedsDragThreshold(Point startPx, Point currentPx) =>
        Math.Abs(currentPx.X - startPx.X) >= SystemParameters.MinimumHorizontalDragDistance ||
        Math.Abs(currentPx.Y - startPx.Y) >= SystemParameters.MinimumVerticalDragDistance;

    private ShapeItem? HitTestShape(Point2D world)
    {
        double hitTolMm = Math.Max(1.5, 6.0 / _viewport.Zoom);
        return _hitTester.HitTestShape(Document, world, hitTolMm);
    }

    internal ShapeItem? HitTestShapeForTest(Point2D world) => HitTestShape(world);

    internal List<Guid> CollectMarqueeHitsForTest(Rect2D box)
    {
        var hits = new List<Guid>();
        _hitTester.CollectShapesInMarquee(Document, box, hits);
        return hits;
    }

    internal Cursor UpdateHoverCursorForTest(Point px, Point2D world)
    {
        UpdateHoverCursor(px, world);
        return SkCanvas.Cursor;
    }

    private static Cursor GetResizeHandleCursor(int handleIndex) => handleIndex switch
    {
        0 or 7 => Cursors.SizeNESW,
        2 or 5 => Cursors.SizeNWSE,
        1 or 6 => Cursors.SizeNS,
        3 or 4 => Cursors.SizeWE,
        _ => Cursors.Arrow
    };

    private void UpdateCursorForIdleTool()
    {
        if (_dragMode != DragMode.None || HasPendingClickState()) return;
        if (IsMouseOver)
        {
            UpdateCursorForCurrentMouse();
        }
        else
        {
            SkCanvas.Cursor = _spacePanDown || ActiveTool == CanvasTool.Pan
                ? Cursors.SizeAll
                : ActiveTool is CanvasTool.Line or CanvasTool.Rectangle or CanvasTool.RoundedRectangle or CanvasTool.Ellipse or CanvasTool.Text
                    ? Cursors.Cross
                    : Cursors.Arrow;
        }
    }

    private void UpdateCursorForCurrentMouse()
    {
        var px = Mouse.GetPosition(SkCanvas);
        UpdateHoverCursor(px, _viewport.ScreenToWorld(px));
    }

    private void UpdateHoverCursor(Point px, Point2D world)
    {
        if (_spacePanDown || ActiveTool == CanvasTool.Pan)
        {
            SkCanvas.Cursor = Cursors.SizeAll;
            return;
        }

        if (ActiveTool is CanvasTool.Line or CanvasTool.Rectangle or CanvasTool.RoundedRectangle or CanvasTool.Ellipse or CanvasTool.Text)
        {
            SkCanvas.Cursor = Cursors.Cross;
            return;
        }

        var selectionSummary = Selection.GetSelectionSummary(Document);
        var selBounds = selectionSummary.Bounds;
        if (!selBounds.IsEmpty)
        {
            var rotHandlePx = CanvasRenderer.GetRotateHandleScreenPos(_viewport, selBounds);
            if (Distance(px, rotHandlePx) <= 9.0)
            {
                SkCanvas.Cursor = Cursors.SizeAll;
                return;
            }

            int handleIdx = HitTestResizeHandle(px, selBounds);
            if (handleIdx >= 0)
            {
                SkCanvas.Cursor = GetResizeHandleCursor(handleIdx);
                return;
            }
        }

        var hit = HitTestShape(world);
        if (hit is { IsLocked: false })
        {
            SkCanvas.Cursor = Cursors.SizeAll;
            return;
        }

        if (selectionSummary.HasUnlockedShape && !selBounds.IsEmpty && selBounds.Contains(world))
        {
            SkCanvas.Cursor = Cursors.SizeAll;
            return;
        }

        SkCanvas.Cursor = Cursors.Arrow;
    }

    private void BeginMutationDrag(string label, Rect2D bounds)
    {
        _pendingUndoLabel = label;
        _dragMovedPastThreshold = false;
        _isLiveSizedResize = false;
        _dragStartBounds = bounds;
        _dragPreviewBounds = bounds;
        _dragDeltaMatrix = Matrix2D.Identity;
        _draggedShapes.Clear();
        _dragStartTransforms.Clear();
        _dragStartSingleSize = default;
        _dragStartSingleCornerRadius = null;
        _dragStartSingleRotationDeg = 0.0;

        foreach (var s in Selection.GetSelectedShapes(Document))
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

    private void ClearDragState()
    {
        _dragMode = DragMode.None;
        _marqueeShift = false;
        _activeHandleIndex = -1;
        _pendingUndoLabel = null;
        _dragMovedPastThreshold = false;
        _isLiveSizedResize = false;
        _dragStartBounds = Rect2D.Empty;
        _dragPreviewBounds = Rect2D.Empty;
        _dragDeltaMatrix = Matrix2D.Identity;
        _draggedShapes.Clear();
        _dragStartTransforms.Clear();
        _dragStartSingleSize = default;
        _dragStartSingleCornerRadius = null;
        _dragStartSingleRotationDeg = 0.0;
    }

    private void CancelActiveDrag(bool notifyTransformBar, bool invalidate)
    {
        bool hadPendingClicks = HasPendingClickState();
        ClearPendingClickStates();

        if (_dragMode == DragMode.None)
        {
            if (hadPendingClicks && invalidate)
            {
                InvalidateCanvas();
            }
            return;
        }

        bool wasMutationDrag = _dragMode is DragMode.MoveShapes or DragMode.ResizeHandle or DragMode.RotateHandle;
        bool hadMoved = _dragMovedPastThreshold;
        InteractiveTransformPreview? restorePreview = null;

        if (_isLiveSizedResize && _draggedShapes.Count == 1 && _draggedShapes[0] is SizedShape sized)
        {
            sized.LocalWidth = _dragStartSingleSize.W;
            sized.LocalHeight = _dragStartSingleSize.H;
            if (sized is RectangleShape rect && _dragStartSingleCornerRadius.HasValue)
            {
                rect.CornerRadius = _dragStartSingleCornerRadius.Value;
            }
            sized.Transform = _dragStartTransforms[0];
        }

        if (notifyTransformBar && wasMutationDrag && hadMoved && _draggedShapes.Count > 0)
        {
            restorePreview = BuildInteractivePreview(
                _dragStartBounds,
                _draggedShapes.Count == 1 ? _dragStartSingleRotationDeg : null,
                _draggedShapes.Count == 1 ? _dragStartSingleCornerRadius : null);
        }

        ClearDragState();

        if (restorePreview.HasValue)
        {
            InteractiveTransformChanged?.Invoke(restorePreview.Value);
        }

        if (invalidate)
        {
            InvalidateCanvas();
        }
    }

    private InteractiveTransformPreview BuildInteractivePreview(
        Rect2D bounds,
        double? singleRotationDegrees,
        double? singleCornerRadius)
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

    internal void BeginMoveDragForTest(Point2D startWorld)
    {
        BeginMutationDrag("Move", Selection.GetSelectionBounds(Document));
        _dragMode = DragMode.MoveShapes;
        _dragStartWorld = startWorld;
        _dragCurrentWorld = startWorld;
    }

    internal void BeginResizeDragForTest(int handleIndex, Point2D startWorld)
    {
        BeginMutationDrag("Resize", Selection.GetSelectionBounds(Document));
        _dragMode = DragMode.ResizeHandle;
        _activeHandleIndex = handleIndex;
        _dragStartWorld = startWorld;
    }

    internal void BeginRotateDragForTest(Point2D startWorld)
    {
        BeginMutationDrag("Rotate", Selection.GetSelectionBounds(Document));
        _dragMode = DragMode.RotateHandle;
        _dragStartWorld = startWorld;
    }

    internal void ApplyMoveDrag(Point2D world)
    {
        if (_draggedShapes.Count == 0) return;

        double dx = world.X - _dragStartWorld.X;
        double dy = world.Y - _dragStartWorld.Y;
        if (SnapToGrid && GridSpacingMm > 0)
        {
            double targetMinX = Math.Round((_dragStartBounds.MinX + dx) / GridSpacingMm) * GridSpacingMm;
            double targetMinY = Math.Round((_dragStartBounds.MinY + dy) / GridSpacingMm) * GridSpacingMm;
            dx = targetMinX - _dragStartBounds.MinX;
            dy = targetMinY - _dragStartBounds.MinY;
        }

        if (Math.Abs(dx) > 1e-3 || Math.Abs(dy) > 1e-3)
        {
            _dragMovedPastThreshold = true;
        }

        _isLiveSizedResize = false;
        _dragDeltaMatrix = Matrix2D.CreateTranslation(dx, dy);
        _dragPreviewBounds = _dragStartBounds.IsEmpty
            ? Rect2D.Empty
            : new Rect2D(_dragStartBounds.X + dx, _dragStartBounds.Y + dy, _dragStartBounds.Width, _dragStartBounds.Height);

        if (_dragMovedPastThreshold)
        {
            InteractiveTransformChanged?.Invoke(BuildInteractivePreview(
                _dragPreviewBounds,
                _draggedShapes.Count == 1 ? _dragStartSingleRotationDeg : null,
                _draggedShapes.Count == 1 ? _dragStartSingleCornerRadius : null));
        }
    }

    internal void ApplyRotateDrag(Point2D world, bool snapTo15Deg = false)
    {
        if (_draggedShapes.Count == 0) return;

        var c = _dragStartBounds.Center;
        double a0 = Math.Atan2(_dragStartWorld.Y - c.Y, _dragStartWorld.X - c.X);
        double a1 = Math.Atan2(world.Y - c.Y, world.X - c.X);
        double deg = (a1 - a0) * 180.0 / Math.PI;
        if (snapTo15Deg)
        {
            deg = Math.Round(deg / 15.0) * 15.0;
        }

        if (Math.Abs(deg) > 1e-2)
        {
            _dragMovedPastThreshold = true;
        }

        _isLiveSizedResize = false;
        _dragDeltaMatrix = Matrix2D.CreateRotationDegrees(deg, c.X, c.Y);
        _dragPreviewBounds = _dragDeltaMatrix.TransformBounds(_dragStartBounds);

        if (_dragMovedPastThreshold)
        {
            double? singleRot = _draggedShapes.Count == 1
                ? Matrix2D.Multiply(_dragDeltaMatrix, _dragStartTransforms[0]).GetRotationDegrees()
                : null;
            InteractiveTransformChanged?.Invoke(BuildInteractivePreview(
                _dragPreviewBounds,
                singleRot,
                _draggedShapes.Count == 1 ? _dragStartSingleCornerRadius : null));
        }
    }

    internal void CommitMutationDrag()
    {
        bool shouldCommit = _dragMovedPastThreshold && _draggedShapes.Count > 0;
        string? undoLabel = _pendingUndoLabel;

        if (shouldCommit)
        {
            if (_isLiveSizedResize && _draggedShapes.Count == 1 && _draggedShapes[0] is SizedShape sized)
            {
                double finalW = sized.LocalWidth;
                double finalH = sized.LocalHeight;
                Matrix2D finalTransform = sized.Transform;
                double? finalCornerRadius = sized is RectangleShape rectFinal ? rectFinal.CornerRadius : null;

                sized.LocalWidth = _dragStartSingleSize.W;
                sized.LocalHeight = _dragStartSingleSize.H;
                if (sized is RectangleShape rectOrig && _dragStartSingleCornerRadius.HasValue)
                {
                    rectOrig.CornerRadius = _dragStartSingleCornerRadius.Value;
                }
                sized.Transform = _dragStartTransforms[0];

                if (undoLabel != null)
                {
                    AboutToMutateDocument?.Invoke(undoLabel);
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
                    AboutToMutateDocument?.Invoke(undoLabel);
                }

                Matrix2D delta = _dragDeltaMatrix;
                for (int i = 0; i < _draggedShapes.Count; i++)
                {
                    _draggedShapes[i].Transform = Matrix2D.Multiply(delta, _dragStartTransforms[i]);
                }
            }
        }

        ClearDragState();

        if (shouldCommit)
        {
            DocumentMutated?.Invoke();
        }
    }

    internal void ApplyResizeDrag(Point2D world, bool preserveAspect = false)
    {
        if (_draggedShapes.Count == 0) return;

        var snapped = _viewport.SnapIfEnabled(world);
        double minX = _dragStartBounds.MinX;
        double minY = _dragStartBounds.MinY;
        double maxX = _dragStartBounds.MaxX;
        double maxY = _dragStartBounds.MaxY;

        bool adjLeft = _activeHandleIndex is 0 or 3 or 5;
        bool adjRight = _activeHandleIndex is 2 or 4 or 7;
        bool adjBottom = _activeHandleIndex is 0 or 1 or 2;
        bool adjTop = _activeHandleIndex is 5 or 6 or 7;

        if (adjLeft) minX = Math.Min(snapped.X, maxX - 0.5);
        if (adjRight) maxX = Math.Max(snapped.X, minX + 0.5);
        if (adjBottom) minY = Math.Min(snapped.Y, maxY - 0.5);
        if (adjTop) maxY = Math.Max(snapped.Y, minY + 0.5);

        double newW = Math.Max(0.5, maxX - minX);
        double newH = Math.Max(0.5, maxY - minY);
        double oldW = Math.Max(0.5, _dragStartBounds.Width);
        double oldH = Math.Max(0.5, _dragStartBounds.Height);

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
            _dragMovedPastThreshold = true;
        }

        double anchorX = adjLeft ? _dragStartBounds.MaxX : _dragStartBounds.MinX;
        double anchorY = adjBottom ? _dragStartBounds.MaxY : _dragStartBounds.MinY;
        if (!adjLeft && !adjRight) anchorX = _dragStartBounds.Center.X;
        if (!adjBottom && !adjTop) anchorY = _dragStartBounds.Center.Y;

        var scaleMat = Matrix2D.CreateScale(sx, sy, anchorX, anchorY);

        if (_draggedShapes.Count == 1 && _dragStartTransforms[0].IsAxisAlignedNoRotation() && _draggedShapes[0] is SizedShape sized)
        {
            _isLiveSizedResize = true;
            _dragDeltaMatrix = Matrix2D.Identity;
            sized.ResizeAxisAligned(_dragStartSingleSize.W * sx, _dragStartSingleSize.H * sy, _dragStartTransforms[0], scaleMat);
            _dragPreviewBounds = sized.GetWorldBounds();

            if (_dragMovedPastThreshold)
            {
                double? liveCornerRadius = sized is RectangleShape rect ? rect.CornerRadius : null;
                InteractiveTransformChanged?.Invoke(BuildInteractivePreview(
                    _dragPreviewBounds,
                    sized.Transform.GetRotationDegrees(),
                    liveCornerRadius));
            }
            return;
        }

        _isLiveSizedResize = false;
        _dragDeltaMatrix = scaleMat;
        _dragPreviewBounds = scaleMat.TransformBounds(_dragStartBounds);

        if (_dragMovedPastThreshold)
        {
            double? singleRot = _draggedShapes.Count == 1
                ? Matrix2D.Multiply(scaleMat, _dragStartTransforms[0]).GetRotationDegrees()
                : null;
            InteractiveTransformChanged?.Invoke(BuildInteractivePreview(
                _dragPreviewBounds,
                singleRot,
                _draggedShapes.Count == 1 ? _dragStartSingleCornerRadius : null));
        }
    }

    private void CommitDrawnShape()
    {
        var p0 = _dragStartWorld;
        var p1 = _dragCurrentWorld;
        if (p0.DistanceTo(p1) < 0.5) return;

        ShapeItem? created = null;
        double minX = Math.Min(p0.X, p1.X);
        double minY = Math.Min(p0.Y, p1.Y);
        double w = Math.Max(0.5, Math.Abs(p1.X - p0.X));
        double h = Math.Max(0.5, Math.Abs(p1.Y - p0.Y));

        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 &&
            ActiveTool is CanvasTool.Rectangle or CanvasTool.RoundedRectangle or CanvasTool.Ellipse)
        {
            double side = Math.Max(w, h);
            w = side;
            h = side;
            if (p1.X < p0.X) minX = p0.X - side;
            if (p1.Y < p0.Y) minY = p0.Y - side;
        }

        switch (ActiveTool)
        {
            case CanvasTool.Line:
                created = new LineShape
                {
                    LayerId = ActiveLayerId,
                    X1 = 0,
                    Y1 = 0,
                    X2 = p1.X - p0.X,
                    Y2 = p1.Y - p0.Y,
                    Transform = Matrix2D.CreateTranslation(p0.X, p0.Y)
                };
                break;

            case CanvasTool.Rectangle:
                created = new RectangleShape
                {
                    LayerId = ActiveLayerId,
                    LocalWidth = w,
                    LocalHeight = h,
                    CornerRadius = 0,
                    Transform = Matrix2D.CreateTranslation(minX, minY)
                };
                break;

            case CanvasTool.RoundedRectangle:
                created = new RectangleShape
                {
                    Name = "Rounded Rectangle",
                    LayerId = ActiveLayerId,
                    LocalWidth = w,
                    LocalHeight = h,
                    CornerRadius = Math.Round(Math.Min(w, h) * 0.15, 2),
                    Transform = Matrix2D.CreateTranslation(minX, minY)
                };
                break;

            case CanvasTool.Ellipse:
                created = new EllipseShape
                {
                    Name = w == h ? "Circle" : "Ellipse",
                    LayerId = ActiveLayerId,
                    LocalWidth = w,
                    LocalHeight = h,
                    Transform = Matrix2D.CreateTranslation(minX, minY)
                };
                break;
        }

        if (created == null) return;

        AboutToMutateDocument?.Invoke($"Draw {created.Name}");
        Document.Shapes.Add(created);
        Selection.SelectSingle(created.Id);
        DocumentMutated?.Invoke();
        ToolCompleted?.Invoke(ActiveTool);
    }

    internal CanvasRenderState BuildRenderStateForTest() => CreateRenderState();

    private CanvasRenderState CreateRenderState()
    {
        bool isMutationDrag = _dragMode is DragMode.MoveShapes or DragMode.ResizeHandle or DragMode.RotateHandle;
        Rect2D selectionBounds = isMutationDrag
            ? _dragPreviewBounds
            : Selection.GetSelectionBounds(Document);
        Matrix2D? dragDelta = isMutationDrag && !_isLiveSizedResize && _dragDeltaMatrix != Matrix2D.Identity
            ? _dragDeltaMatrix
            : null;

        return new CanvasRenderState(
            Document,
            Machine,
            Selection.SelectedIds,
            selectionBounds,
            ShowToolpathOverlay,
            ToolpathOverlay,
            LaserHeadPosMm,
            LaserIsFiring,
            _dragMode == DragMode.Marquee,
            _dragMode == DragMode.DrawShape,
            ActiveTool,
            _dragStartWorld,
            _dragCurrentWorld,
            (Keyboard.Modifiers & ModifierKeys.Shift) != 0,
            dragDelta);
    }

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        if (_renderer == null) return;

        var state = CreateRenderState();

        _renderer.Render(
            e.Surface.Canvas,
            e.Info.Width,
            (float)SkCanvas.ActualWidth,
            (float)SkCanvas.ActualHeight,
            _viewport,
            state);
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

    private static double Distance(Point a, Point b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
