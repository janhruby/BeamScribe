using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BeamScribe.App.ViewModels;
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
    private DragMode _dragMode = DragMode.None;
    private Point _lastMousePx;
    private Point2D _dragStartWorld;
    private Point2D _dragCurrentWorld;
    private int _activeHandleIndex = -1;
    private Rect2D _dragStartBounds;
    private Dictionary<Guid, Matrix2D> _dragStartTransforms = new();
    private Dictionary<Guid, (double W, double H)> _dragStartRectSizes = new();
    private bool _spacePanDown;
    private string? _pendingUndoLabel;
    private bool _undoPushedForDrag;

    public double ZoomPercent => _viewport.ZoomPercent;

    public event Action<string>? AboutToMutateDocument;
    public event Action? InteractiveTransformChanged;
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
            _dragMode = DragMode.Pan;
            SkCanvas.Cursor = Cursors.SizeAll;
            SkCanvas.CaptureMouse();
            return;
        }

        if (e.ChangedButton == MouseButton.Right)
        {
            var rightHit = HitTestShape(world);
            if (rightHit != null)
            {
                if (!Selection.SelectedIds.Contains(rightHit.Id))
                {
                    Selection.SelectSingle(rightHit.Id);
                    InvalidateCanvas();
                }
                e.Handled = true;
                return;
            }

            var rightBounds = Selection.GetSelectionBounds(Document);
            if (Selection.SelectedIds.Count > 1 && !rightBounds.IsEmpty && rightBounds.Contains(world))
            {
                e.Handled = true;
            }
            return;
        }

        if (e.ChangedButton != MouseButton.Left) return;

        if (ActiveTool == CanvasTool.Text)
        {
            TextToolRequested?.Invoke(_viewport.SnapIfEnabled(world));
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

        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (hit != null)
        {
            if (shift)
                Selection.Toggle(hit.Id);
            else if (!Selection.SelectedIds.Contains(hit.Id))
                Selection.SelectSingle(hit.Id);

            if (!hit.IsLocked)
            {
                BeginMutationDrag("Move", Selection.GetSelectionBounds(Document));
                _dragMode = DragMode.MoveShapes;
                _dragStartWorld = world;
                _dragCurrentWorld = world;
                SkCanvas.Cursor = Cursors.SizeAll;
                SkCanvas.CaptureMouse();
            }
            InvalidateCanvas();
            return;
        }

        if (!shift) Selection.Clear();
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
        CursorMovedMm?.Invoke(world);

        if (_dragMode == DragMode.None)
        {
            UpdateHoverCursor(px, world);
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
                    ApplyResizeDrag(world, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
                    InvalidateCanvas();
                    break;
                }

            case DragMode.RotateHandle:
                {
                    ApplyRotateDrag(world, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
                    InvalidateCanvas();
                    break;
                }
        }
    }

    private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode == DragMode.None) return;

        var mode = _dragMode;
        _dragMode = DragMode.None;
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
                foreach (var s in Document.Shapes)
                {
                    if (!s.IsVisible || !IsShapeLayerVisible(s)) continue;
                    var sb = s.GetWorldBounds();
                    if (!sb.IsEmpty && box.Intersects(sb))
                    {
                        hits.Add(s.Id);
                    }
                }
                Selection.AddRange(hits);
            }
        }
        else if (mode is DragMode.MoveShapes or DragMode.ResizeHandle or DragMode.RotateHandle)
        {
            CommitMutationDrag();
        }

        _pendingUndoLabel = null;
        _undoPushedForDrag = false;
        var upPx = e.GetPosition(SkCanvas);
        UpdateHoverCursor(upPx, _viewport.ScreenToWorld(upPx));
        InvalidateCanvas();
    }

    private void OnCanvasMouseLeave(object sender, MouseEventArgs e)
    {
        if (_dragMode == DragMode.None)
        {
            SkCanvas.Cursor = Cursors.Arrow;
        }
    }

    private void OnCanvasMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode != DragMode.None) return;

        var world = _viewport.ScreenToWorld(e.GetPosition(SkCanvas));
        var hit = HitTestShape(world);
        if (hit != null)
        {
            if (!Selection.SelectedIds.Contains(hit.Id))
            {
                Selection.SelectSingle(hit.Id);
                InvalidateCanvas();
            }
            ShapeContextMenuRequested?.Invoke(this);
            e.Handled = true;
            return;
        }

        var selBounds = Selection.GetSelectionBounds(Document);
        if (Selection.SelectedIds.Count > 1 && !selBounds.IsEmpty && selBounds.Contains(world))
        {
            ShapeContextMenuRequested?.Invoke(this);
            e.Handled = true;
        }
    }

    private ShapeItem? HitTestShape(Point2D world)
    {
        double hitTolMm = Math.Max(1.5, 6.0 / _viewport.Zoom);
        for (int i = Document.Shapes.Count - 1; i >= 0; i--)
        {
            var s = Document.Shapes[i];
            if (!s.IsVisible || !IsShapeLayerVisible(s)) continue;
            if (s.HitTest(world, hitTolMm))
            {
                return s;
            }
        }
        return null;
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
        if (_dragMode != DragMode.None) return;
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

        var selBounds = Selection.GetSelectionBounds(Document);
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

        if (!selBounds.IsEmpty && selBounds.Contains(world))
        {
            foreach (var selected in Selection.GetSelectedShapes(Document))
            {
                if (!selected.IsLocked)
                {
                    SkCanvas.Cursor = Cursors.SizeAll;
                    return;
                }
            }
        }

        SkCanvas.Cursor = Cursors.Arrow;
    }

    private void BeginMutationDrag(string label, Rect2D bounds)
    {
        _pendingUndoLabel = label;
        _undoPushedForDrag = false;
        _dragStartBounds = bounds;
        _dragStartTransforms = new Dictionary<Guid, Matrix2D>();
        _dragStartRectSizes = new Dictionary<Guid, (double, double)>();

        foreach (var s in Selection.GetSelectedShapes(Document))
        {
            _dragStartTransforms[s.Id] = s.Transform;
            if (s is RectangleShape r) _dragStartRectSizes[s.Id] = (r.LocalWidth, r.LocalHeight);
            else if (s is EllipseShape el) _dragStartRectSizes[s.Id] = (el.LocalWidth, el.LocalHeight);
        }
    }

    private void EnsureUndoCheckpointForDrag()
    {
        if (_undoPushedForDrag || _pendingUndoLabel == null) return;
        _undoPushedForDrag = true;

        // Restore pre-drag state briefly so UndoRedo captures clean before-drag snapshot
        var currentTransforms = new Dictionary<Guid, Matrix2D>();
        var currentSizes = new Dictionary<Guid, (double W, double H)>();
        var selected = Selection.GetSelectedShapes(Document);

        foreach (var s in selected)
        {
            currentTransforms[s.Id] = s.Transform;
            if (s is RectangleShape r)
            {
                currentSizes[s.Id] = (r.LocalWidth, r.LocalHeight);
                if (_dragStartRectSizes.TryGetValue(s.Id, out var origSz))
                {
                    r.LocalWidth = origSz.W;
                    r.LocalHeight = origSz.H;
                }
            }
            else if (s is EllipseShape el)
            {
                currentSizes[s.Id] = (el.LocalWidth, el.LocalHeight);
                if (_dragStartRectSizes.TryGetValue(s.Id, out var origSz))
                {
                    el.LocalWidth = origSz.W;
                    el.LocalHeight = origSz.H;
                }
            }

            if (_dragStartTransforms.TryGetValue(s.Id, out var origT))
                s.Transform = origT;
        }

        AboutToMutateDocument?.Invoke(_pendingUndoLabel);

        foreach (var s in selected)
        {
            s.Transform = currentTransforms[s.Id];
            if (s is RectangleShape r && currentSizes.TryGetValue(s.Id, out var rsz))
            {
                r.LocalWidth = rsz.W;
                r.LocalHeight = rsz.H;
            }
            else if (s is EllipseShape el && currentSizes.TryGetValue(s.Id, out var esz))
            {
                el.LocalWidth = esz.W;
                el.LocalHeight = esz.H;
            }
        }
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
            EnsureUndoCheckpointForDrag();
        }

        var shiftMat = Matrix2D.CreateTranslation(dx, dy);
        foreach (var s in Selection.GetSelectedShapes(Document))
        {
            if (_dragStartTransforms.TryGetValue(s.Id, out var orig))
                s.Transform = Matrix2D.Multiply(shiftMat, orig);
        }

        if (_undoPushedForDrag) InteractiveTransformChanged?.Invoke();
    }

    internal void ApplyRotateDrag(Point2D world, bool snapTo15Deg = false)
    {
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
            EnsureUndoCheckpointForDrag();
        }

        var rot = Matrix2D.CreateRotationDegrees(deg, c.X, c.Y);
        foreach (var s in Selection.GetSelectedShapes(Document))
        {
            if (_dragStartTransforms.TryGetValue(s.Id, out var orig))
                s.Transform = Matrix2D.Multiply(rot, orig);
        }

        if (_undoPushedForDrag) InteractiveTransformChanged?.Invoke();
    }

    internal void CommitMutationDrag()
    {
        bool pushed = _undoPushedForDrag;
        _dragMode = DragMode.None;
        _pendingUndoLabel = null;
        _undoPushedForDrag = false;

        if (pushed)
        {
            DocumentMutated?.Invoke();
        }
    }

    internal void ApplyResizeDrag(Point2D world, bool preserveAspect = false)
    {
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
            EnsureUndoCheckpointForDrag();
        }

        double anchorX = adjLeft ? _dragStartBounds.MaxX : _dragStartBounds.MinX;
        double anchorY = adjBottom ? _dragStartBounds.MaxY : _dragStartBounds.MinY;
        if (!adjLeft && !adjRight) anchorX = _dragStartBounds.Center.X;
        if (!adjBottom && !adjTop) anchorY = _dragStartBounds.Center.Y;

        var scaleMat = Matrix2D.CreateScale(sx, sy, anchorX, anchorY);
        var selected = Selection.GetSelectedShapes(Document);

        foreach (var s in selected)
        {
            if (!_dragStartTransforms.TryGetValue(s.Id, out var orig)) continue;

            if (selected.Count == 1 && orig.IsAxisAlignedNoRotation() && _dragStartRectSizes.TryGetValue(s.Id, out var sz))
            {
                if (s is RectangleShape rect)
                {
                    rect.LocalWidth = Math.Max(0.1, sz.W * sx);
                    rect.LocalHeight = Math.Max(0.1, sz.H * sy);
                    rect.CornerRadius = Math.Min(rect.CornerRadius, Math.Min(rect.LocalWidth, rect.LocalHeight) * 0.5);
                    var pt = scaleMat.TransformPoint(new Point2D(orig.Tx, orig.Ty));
                    s.Transform = new Matrix2D(orig.M11, 0, 0, orig.M22, pt.X, pt.Y);
                    continue;
                }
                if (s is EllipseShape ell)
                {
                    ell.LocalWidth = Math.Max(0.1, sz.W * sx);
                    ell.LocalHeight = Math.Max(0.1, sz.H * sy);
                    var pt = scaleMat.TransformPoint(new Point2D(orig.Tx, orig.Ty));
                    s.Transform = new Matrix2D(orig.M11, 0, 0, orig.M22, pt.X, pt.Y);
                    continue;
                }
            }

            s.Transform = Matrix2D.Multiply(scaleMat, orig);
        }

        if (_undoPushedForDrag) InteractiveTransformChanged?.Invoke();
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

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        if (_renderer == null) return;

        var state = new CanvasRenderState(
            Document,
            Machine,
            Selection.SelectedIds,
            Selection.GetSelectionBounds(Document),
            ShowToolpathOverlay,
            ToolpathOverlay,
            LaserHeadPosMm,
            LaserIsFiring,
            _dragMode == DragMode.Marquee,
            _dragMode == DragMode.DrawShape,
            ActiveTool,
            _dragStartWorld,
            _dragCurrentWorld,
            (Keyboard.Modifiers & ModifierKeys.Shift) != 0);

        _renderer.Render(
            e.Surface.Canvas,
            e.Info.Width,
            (float)SkCanvas.ActualWidth,
            (float)SkCanvas.ActualHeight,
            _viewport,
            state);
    }

    private bool IsShapeLayerVisible(ShapeItem shape)
    {
        foreach (var (leaf, _) in shape.EnumerateLeafShapesWithTransform())
        {
            var layer = Document.GetLayer(leaf.LayerId);
            if (layer == null || layer.IsVisible) return true;
        }
        return false;
    }

    private int HitTestResizeHandle(Point px, Rect2D bounds)
    {
        var handles = CanvasRenderer.GetResizeHandleScreenPositions(_viewport, bounds);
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
