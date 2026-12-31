using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;
using SkiaSharp.Views.Desktop;

namespace BeamScribe.App.Controls;

public partial class LaserCanvasControl : UserControl, ICanvasController
{
    private readonly CanvasViewport _viewport = new();
    private readonly DocumentHitTester _hitTester = new();
    private readonly CanvasInteractionController _interaction;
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

    public bool ShowGrid { get => _viewport.ShowGrid; set => _viewport.ShowGrid = value; }
    public bool SnapToGrid { get => _viewport.SnapToGrid; set => _viewport.SnapToGrid = value; }
    public double GridSpacingMm { get => _viewport.GridSpacingMm; set => _viewport.GridSpacingMm = value; }
    public bool ShowToolpathOverlay { get; set; }
    public ToolpathJob? ToolpathOverlay { get; set; }
    public Point2D? LaserHeadPosMm { get; set; }
    public bool LaserIsFiring { get; set; }
    public bool IsInteractiveDragActive => _interaction.IsInteractiveDragActive;
    public double ZoomPercent => _viewport.ZoomPercent;

    private bool _initialFitDone;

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
        _interaction = new CanvasInteractionController(_viewport, _hitTester);
        KeyDown += OnControlKeyDown;
        KeyUp += OnControlKeyUp;
        Unloaded += (_, _) =>
        {
            _renderer?.Dispose();
            _renderer = null;
        };
        Loaded += (_, _) => _renderer ??= new CanvasRenderer();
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

    public void InvalidateCanvas()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(SkCanvas.InvalidateVisual);
            return;
        }
        SkCanvas.InvalidateVisual();
    }

    public void ZoomToFit()
    {
        _viewport.ZoomToFit(SkCanvas.ActualWidth, SkCanvas.ActualHeight, Machine.WorkAreaWidthMm, Machine.WorkAreaHeightMm);
        ZoomChanged?.Invoke(_viewport.ZoomPercent);
        InvalidateCanvas();
    }

    public void SetToolpathOverlay(ToolpathJob? job, long version = 0)
    {
        ToolpathOverlay = job;
        InvalidateCanvas();
    }

    public void SetLaserHeadState(Point2D? positionMm, bool isFiring)
    {
        LaserHeadPosMm = positionMm;
        LaserIsFiring = isFiring;
        InvalidateCanvas();
    }

    public void RefreshContextMenu() => ShapeContextMenuRequested?.Invoke(this);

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
        if (e.Key == Key.Space && !_interaction.SpacePanDown)
        {
            _interaction.SpacePanDown = true;
            if (_interaction.CurrentDragMode == CanvasInteractionController.DragMode.None) UpdateCursorForCurrentMouse();
        }
    }

    private void OnControlKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && _interaction.SpacePanDown)
        {
            _interaction.SpacePanDown = false;
            if (_interaction.CurrentDragMode == CanvasInteractionController.DragMode.None) UpdateCursorForCurrentMouse();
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
        var world = _viewport.ScreenToWorld(px);

        if (e.ChangedButton == MouseButton.Middle ||
            (e.ChangedButton == MouseButton.Left && (_interaction.SpacePanDown || ActiveTool == CanvasTool.Pan)))
        {
            _interaction.TryBeginPan(px);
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
        var cursor = _interaction.HandleLeftMouseDown(px, world, shift, ActiveTool, Document, Selection, out bool capture, out bool invalidate);
        SkCanvas.Cursor = ToWpfCursor(cursor);
        if (capture) SkCanvas.CaptureMouse();
        if (invalidate) InvalidateCanvas();
    }

    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        var px = e.GetPosition(SkCanvas);
        HandleMouseMove(px, _viewport.ScreenToWorld(px), (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
    }

    internal void HandleMouseMove(Point px, Point2D world, bool shift = false)
    {
        CursorMovedMm?.Invoke(world);
        _interaction.HandleMouseMove(px, world, shift, ActiveTool, Document, Selection, out bool invalidate, out var newCursor, out var preview);
        if (newCursor.HasValue) SkCanvas.Cursor = ToWpfCursor(newCursor.Value);
        if (preview.HasValue) InteractiveTransformChanged?.Invoke(preview.Value);
        if (invalidate) InvalidateCanvas();
    }

    private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Right) return;
        var upPx = e.GetPosition(SkCanvas);
        HandlePointerUp(upPx, _viewport.ScreenToWorld(upPx), IsPointInsideCanvas(upPx));
    }

    internal void HandlePointerUp(Point upPx, Point2D upWorld, bool isInsideCanvas = true)
    {
        _interaction.HandlePointerUp(
            upPx,
            upWorld,
            isInsideCanvas,
            ActiveTool,
            ActiveLayerId,
            (Keyboard.Modifiers & ModifierKeys.Shift) != 0,
            Document,
            Selection,
            AboutToMutateDocument,
            DocumentMutated,
            TextToolRequested,
            ToolCompleted,
            out bool releaseCapture,
            out bool invalidate,
            out var newCursor);

        if (releaseCapture) SkCanvas.ReleaseMouseCapture();
        if (newCursor.HasValue) SkCanvas.Cursor = ToWpfCursor(newCursor.Value);
        if (invalidate) InvalidateCanvas();
    }

    private void OnCanvasLostMouseCapture(object sender, MouseEventArgs e) =>
        CancelActiveDrag(notifyTransformBar: true, invalidate: true);

    internal void HandleLostMouseCaptureForTest() =>
        CancelActiveDrag(notifyTransformBar: true, invalidate: true);

    private void OnCanvasMouseLeave(object sender, MouseEventArgs e)
    {
        if (_interaction.CurrentDragMode == CanvasInteractionController.DragMode.None && !_interaction.HasPendingClickState())
        {
            SkCanvas.Cursor = Cursors.Arrow;
        }
    }

    private void OnCanvasMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_interaction.CurrentDragMode != CanvasInteractionController.DragMode.None) return;
        var px = e.GetPosition(SkCanvas);
        if (HandleRightMouseUp(_viewport.ScreenToWorld(px), IsPointInsideCanvas(px)))
        {
            e.Handled = true;
        }
    }

    internal bool HandleRightMouseDown(Point2D world) => _interaction.HandleRightMouseDown(world, Document, Selection);

    internal bool HandleRightMouseUp(Point2D world, bool isInsideCanvas = true)
    {
        bool openMenu = _interaction.HandleRightMouseUp(world, isInsideCanvas, Document, Selection, out bool selectionChanged);
        if (SkCanvas.IsMouseCaptured && _interaction.CurrentDragMode == CanvasInteractionController.DragMode.None && !_interaction.HasPendingClickState())
        {
            SkCanvas.ReleaseMouseCapture();
        }
        if (selectionChanged) InvalidateCanvas();
        if (openMenu) ShapeContextMenuRequested?.Invoke(this);
        return openMenu;
    }

    internal ShapeItem? HitTestShapeForTest(Point2D world) => _interaction.HitTestShape(Document, world);
    internal List<Guid> CollectMarqueeHitsForTest(Rect2D box) => _interaction.CollectMarqueeHits(Document, box);

    internal Cursor UpdateHoverCursorForTest(Point px, Point2D world)
    {
        var cursor = ToWpfCursor(_interaction.ResolveHoverCursor(px, world, ActiveTool, Document, Selection));
        SkCanvas.Cursor = cursor;
        return cursor;
    }

    internal void BeginMoveDragForTest(Point2D startWorld) => _interaction.BeginMoveDrag(startWorld, Document, Selection);
    internal void BeginResizeDragForTest(int handleIndex, Point2D startWorld) => _interaction.BeginResizeDrag(handleIndex, startWorld, Document, Selection);
    internal void BeginRotateDragForTest(Point2D startWorld) => _interaction.BeginRotateDrag(startWorld, Document, Selection);

    internal void ApplyMoveDrag(Point2D world)
    {
        var preview = _interaction.ApplyMoveDrag(world);
        if (preview.HasValue) InteractiveTransformChanged?.Invoke(preview.Value);
    }

    internal void ApplyRotateDrag(Point2D world, bool snapTo15Deg = false)
    {
        var preview = _interaction.ApplyRotateDrag(world, snapTo15Deg);
        if (preview.HasValue) InteractiveTransformChanged?.Invoke(preview.Value);
    }

    internal void ApplyResizeDrag(Point2D world, bool preserveAspect = false)
    {
        var preview = _interaction.ApplyResizeDrag(world, preserveAspect);
        if (preview.HasValue) InteractiveTransformChanged?.Invoke(preview.Value);
    }

    internal void CommitMutationDrag()
    {
        if (_interaction.CommitMutationDrag(AboutToMutateDocument))
        {
            DocumentMutated?.Invoke();
        }
    }

    internal CanvasRenderState BuildRenderStateForTest() => CreateRenderState();

    private void CancelActiveDrag(bool notifyTransformBar, bool invalidate)
    {
        var restorePreview = _interaction.CancelActiveDrag(notifyTransformBar, out bool shouldInvalidate);
        if (restorePreview.HasValue) InteractiveTransformChanged?.Invoke(restorePreview.Value);
        if (invalidate && shouldInvalidate) InvalidateCanvas();
    }

    private void UpdateCursorForIdleTool()
    {
        if (_interaction.CurrentDragMode != CanvasInteractionController.DragMode.None || _interaction.HasPendingClickState()) return;
        if (IsMouseOver) UpdateCursorForCurrentMouse();
        else SkCanvas.Cursor = ToWpfCursor(_interaction.ResolveIdleToolCursor(ActiveTool));
    }

    private void UpdateCursorForCurrentMouse()
    {
        var px = Mouse.GetPosition(SkCanvas);
        SkCanvas.Cursor = ToWpfCursor(_interaction.ResolveHoverCursor(px, _viewport.ScreenToWorld(px), ActiveTool, Document, Selection));
    }

    private bool IsPointInsideCanvas(Point px)
    {
        double width = SkCanvas.ActualWidth;
        double height = SkCanvas.ActualHeight;
        return width <= 0 || height <= 0
            ? px.X >= 0 && px.Y >= 0
            : px.X >= 0 && px.Y >= 0 && px.X <= width && px.Y <= height;
    }

    private CanvasRenderState CreateRenderState()
    {
        var (selectionBounds, dragDelta, dragStartWorld, dragCurrentWorld) = _interaction.GetRenderOverlayState(Document, Selection);
        return new CanvasRenderState(
            Document,
            Machine,
            Selection.SelectedIds,
            selectionBounds,
            ShowToolpathOverlay,
            ToolpathOverlay,
            LaserHeadPosMm,
            LaserIsFiring,
            _interaction.CurrentDragMode == CanvasInteractionController.DragMode.Marquee,
            _interaction.CurrentDragMode == CanvasInteractionController.DragMode.DrawShape,
            ActiveTool,
            dragStartWorld,
            dragCurrentWorld,
            (Keyboard.Modifiers & ModifierKeys.Shift) != 0,
            dragDelta);
    }

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        if (_renderer == null) return;
        _renderer.Render(e.Surface.Canvas, e.Info.Width, (float)SkCanvas.ActualWidth, (float)SkCanvas.ActualHeight, _viewport, CreateRenderState());
    }

    private static Cursor ToWpfCursor(CanvasCursorKind cursor) => cursor switch
    {
        CanvasCursorKind.Cross => Cursors.Cross,
        CanvasCursorKind.SizeAll => Cursors.SizeAll,
        CanvasCursorKind.SizeNS => Cursors.SizeNS,
        CanvasCursorKind.SizeWE => Cursors.SizeWE,
        CanvasCursorKind.SizeNESW => Cursors.SizeNESW,
        CanvasCursorKind.SizeNWSE => Cursors.SizeNWSE,
        _ => Cursors.Arrow
    };
}
