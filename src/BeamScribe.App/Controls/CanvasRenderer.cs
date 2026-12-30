using System.Windows;
using BeamScribe.App.Theme;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;
using SkiaSharp;

namespace BeamScribe.App.Controls;

public sealed class CanvasRenderer : IDisposable
{
    private static readonly SKColor DefaultShapeColor = new(0x25, 0x63, 0xEB);
    internal const int LeafPathEvictionThresholdFrames = CanvasShapePathCache.EvictionThresholdFrames;
    internal const int MaxGridLinesPerAxis = CanvasBedAndRulerRenderer.MaxGridLinesPerAxis;

    private readonly record struct CachedLayerRenderInfo(LaserLayer Layer, SKColor Color);

    private readonly CanvasPaintResources _paints = new();
    private readonly CanvasShapePathCache _shapePathCache = new();
    private readonly Dictionary<Guid, CachedLayerRenderInfo> _layerMap = new();
    private readonly ToolpathOverlayPathCache _toolpathOverlayCache = new();
    private bool _disposed;

    internal int LastDrawnLeafCount { get; private set; }
    internal int LastCulledShapeCount { get; private set; }
    internal int LastRebuiltPathCount => _shapePathCache.LastRebuiltPathCount;
    internal int CachedLeafPathCount => _shapePathCache.CachedCount;
    internal int CachedDashEffectCount => _paints.CachedDashEffectCount;
    internal int LastDrawnGridLineCount { get; private set; }
    internal int ToolpathOverlayRebuildCount => _toolpathOverlayCache.RebuildCount;
    internal bool HasCachedToolpathOverlay => _toolpathOverlayCache.HasCachedPaths;

    public void Render(SKCanvas canvas, int pixelWidth, float viewW, float viewH, CanvasViewport viewport, CanvasRenderState state)
    {
        canvas.Clear(new SKColor(0x1C, 0x1C, 0x1C));

        double dpiX = viewW > 0 ? pixelWidth / (double)viewW : 1.0;
        canvas.Save();
        canvas.Scale((float)dpiX, (float)dpiX);

        canvas.Save();
        canvas.ClipRect(new SKRect(CanvasViewport.RulerPx, CanvasViewport.RulerPx, viewW, viewH));
        LastDrawnGridLineCount = CanvasBedAndRulerRenderer.DrawWorkBed(canvas, viewport, viewW, viewH, state.Machine, _paints);
        DrawShapes(canvas, viewport, viewW, viewH, state.Document, state.SelectedIds, state.DragDeltaMatrix);
        DrawToolpathOverlay(canvas, viewport, state);
        DrawSelectionGizmo(canvas, viewport, state.SelectionBounds);
        DrawInteractivePreview(canvas, viewport, state);
        DrawLaserHeadCrosshair(canvas, viewport, state);
        canvas.Restore();

        CanvasBedAndRulerRenderer.DrawRulers(canvas, viewW, viewH, viewport, _paints);
        canvas.Restore();
    }

    internal static Rect2D ComputeVisibleWorldBounds(CanvasViewport viewport, float viewW, float viewH) =>
        CanvasBedAndRulerRenderer.ComputeVisibleWorldBounds(viewport, viewW, viewH);

    private void DrawShapes(
        SKCanvas canvas,
        CanvasViewport viewport,
        float viewW,
        float viewH,
        LaserDocument doc,
        IReadOnlySet<Guid> selectedIds,
        Matrix2D? dragDeltaMatrix)
    {
        const double renderToleranceMm = 0.08;
        LastDrawnLeafCount = 0;
        LastCulledShapeCount = 0;

        _shapePathCache.BeginFrame(doc);

        double zoom = viewport.Zoom;
        if (!double.IsFinite(zoom) || zoom <= 0.0) return;
        float zoomF = (float)zoom;
        float panXF = (float)viewport.PanX;
        float panYF = (float)viewport.PanY;
        if (!float.IsFinite(zoomF) || zoomF <= 0f || !float.IsFinite(panXF) || !float.IsFinite(panYF)) return;

        var visibleWorldBounds = ComputeVisibleWorldBounds(viewport, viewW, viewH);
        if (visibleWorldBounds.IsEmpty) return;

        _layerMap.Clear();
        for (int i = 0; i < doc.Layers.Count; i++)
        {
            var l = doc.Layers[i];
            _layerMap[l.Id] = new CachedLayerRenderInfo(l, ParseSkColor(l.ColorHex));
        }

        float selectedStrokeWidth = 2.0f / zoomF;
        float normalStrokeWidth = 1.4f / zoomF;
        float minDashWorld = 1.0f / zoomF;

        bool hasDragDelta = dragDeltaMatrix.HasValue && dragDeltaMatrix.Value != Matrix2D.Identity && selectedIds.Count > 0;
        Matrix2D dragDelta = hasDragDelta ? dragDeltaMatrix!.Value : Matrix2D.Identity;
        SKMatrix skDragDelta = hasDragDelta ? ToSkMatrix(dragDelta) : SKMatrix.Identity;
        float dragStrokeWidth = hasDragDelta ? ComputeDragStrokeWidth(dragDelta, selectedStrokeWidth) : selectedStrokeWidth;

        canvas.Save();
        canvas.Translate(panXF, panYF);
        canvas.Scale(zoomF, -zoomF);
        try
        {
            foreach (var shape in doc.Shapes)
            {
                if (!shape.IsVisible) continue;
                bool isSelected = selectedIds.Contains(shape.Id);
                bool applyDragDelta = hasDragDelta && isSelected;

                var shapeBounds = shape.GetWorldBounds(renderToleranceMm);
                if (applyDragDelta && !shapeBounds.IsEmpty)
                {
                    shapeBounds = dragDelta.TransformBounds(shapeBounds);
                }
                if (shapeBounds.IsEmpty || !shapeBounds.Intersects(visibleWorldBounds))
                {
                    LastCulledShapeCount++;
                    continue;
                }

                if (applyDragDelta)
                {
                    canvas.Save();
                    canvas.Concat(in skDragDelta);
                }
                try
                {
                    DrawShapeLeaves(
                        canvas,
                        shape,
                        visibleWorldBounds,
                        renderToleranceMm,
                        dragDelta,
                        applyDragDelta,
                        isSelected,
                        dragStrokeWidth,
                        selectedStrokeWidth,
                        normalStrokeWidth,
                        minDashWorld);
                }
                finally
                {
                    if (applyDragDelta)
                    {
                        canvas.Restore();
                    }
                }
            }
        }
        finally
        {
            _paints.ShapeStroke.PathEffect = null;
            canvas.Restore();
        }

        _shapePathCache.EvictStaleIfNeeded(LastDrawnLeafCount);
    }

    private void DrawShapeLeaves(
        SKCanvas canvas,
        ShapeItem shape,
        Rect2D visibleWorldBounds,
        double renderToleranceMm,
        Matrix2D dragDelta,
        bool applyDragDelta,
        bool isSelected,
        float dragStrokeWidth,
        float selectedStrokeWidth,
        float normalStrokeWidth,
        float minDashWorld)
    {
        foreach (var (leaf, worldTransform) in shape.EnumerateLeafShapesWithTransform())
        {
            if (!leaf.IsVisible) continue;
            LaserLayer? layer = null;
            SKColor color = DefaultShapeColor;
            if (_layerMap.TryGetValue(leaf.LayerId, out var layerInfo))
            {
                layer = layerInfo.Layer;
                if (!layer.IsVisible) continue;
                color = layerInfo.Color;
            }

            var leafBounds = leaf.GetWorldBounds(worldTransform, renderToleranceMm);
            if (applyDragDelta && !leafBounds.IsEmpty)
            {
                leafBounds = dragDelta.TransformBounds(leafBounds);
            }
            if (leafBounds.IsEmpty || !leafBounds.Intersects(visibleWorldBounds))
            {
                LastCulledShapeCount++;
                continue;
            }

            var polys = leaf.GetCachedWorldPolylines(worldTransform, renderToleranceMm);
            if (polys.Count == 0) continue;

            LastDrawnLeafCount++;
            var skPath = _shapePathCache.GetOrBuildWorldPath(leaf, polys);

            if (layer?.Mode == LaserOperationMode.Fill)
            {
                _paints.ShapeFill.Color = color.WithAlpha(65);
                canvas.DrawPath(skPath, _paints.ShapeFill);
            }

            _paints.ShapeStroke.Color = color;
            _paints.ShapeStroke.StrokeWidth = applyDragDelta
                ? dragStrokeWidth
                : (isSelected ? selectedStrokeWidth : normalStrokeWidth);

            DrawLeafStroke(canvas, skPath, layer, minDashWorld);
        }
    }

    private void DrawLeafStroke(SKCanvas canvas, SKPath skPath, LaserLayer? layer, float minDashWorld)
    {
        if (layer?.Mode != LaserOperationMode.Dashed)
        {
            canvas.DrawPath(skPath, _paints.ShapeStroke);
            return;
        }

        double dashMm = Math.Max(DashedPathGenerator.MinDashLengthMm, double.IsFinite(layer.DashLengthMm) ? layer.DashLengthMm : 3.0);
        double gapMm = double.IsFinite(layer.DashGapMm) ? Math.Max(0.0, layer.DashGapMm) : 0.0;
        if (gapMm <= 1e-4)
        {
            canvas.DrawPath(skPath, _paints.ShapeStroke);
            return;
        }

        float dashWorld = Math.Max(minDashWorld, (float)dashMm);
        float gapWorld = Math.Max(minDashWorld, (float)gapMm);
        if (!float.IsFinite(dashWorld) || !float.IsFinite(gapWorld) || dashWorld <= 0f || gapWorld <= 0f)
        {
            canvas.DrawPath(skPath, _paints.ShapeStroke);
            return;
        }

        _paints.ShapeStroke.PathEffect = _paints.GetOrCreateDashEffect(dashWorld, gapWorld);
        try
        {
            canvas.DrawPath(skPath, _paints.ShapeStroke);
        }
        finally
        {
            _paints.ShapeStroke.PathEffect = null;
        }
    }

    private void DrawToolpathOverlay(SKCanvas canvas, CanvasViewport viewport, CanvasRenderState state)
    {
        if (!state.ShowToolpathOverlay || state.ToolpathOverlay is null)
        {
            _toolpathOverlayCache.Reset();
            return;
        }

        double zoom = viewport.Zoom;
        if (!double.IsFinite(zoom) || zoom <= 0.0) return;
        float zoomF = (float)zoom;
        float panXF = (float)viewport.PanX;
        float panYF = (float)viewport.PanY;
        if (!float.IsFinite(zoomF) || zoomF <= 0f || !float.IsFinite(panXF) || !float.IsFinite(panYF)) return;

        float dashWorld = ToolpathPalette.TravelDashLengthPx / zoomF;
        if (!float.IsFinite(dashWorld) || dashWorld <= 0f) return;

        _toolpathOverlayCache.Update(state.ToolpathOverlay);

        var travelPath = _toolpathOverlayCache.TravelPath;
        var overscanPath = _toolpathOverlayCache.OverscanPath;
        var cutPath = _toolpathOverlayCache.CutPath;
        if (travelPath is null && overscanPath is null && cutPath is null) return;

        _paints.EnsureTravelDashEffect(zoomF);
        _paints.TravelPaint.StrokeWidth = 1f / zoomF;
        _paints.OverscanOverlayPaint.StrokeWidth = 1f / zoomF;
        _paints.CutOverlayPaint.StrokeWidth = 1.2f / zoomF;

        canvas.Save();
        canvas.Translate(panXF, panYF);
        canvas.Scale(zoomF, -zoomF);
        try
        {
            if (travelPath is { IsEmpty: false }) canvas.DrawPath(travelPath, _paints.TravelPaint);
            if (overscanPath is { IsEmpty: false }) canvas.DrawPath(overscanPath, _paints.OverscanOverlayPaint);
            if (cutPath is { IsEmpty: false }) canvas.DrawPath(cutPath, _paints.CutOverlayPaint);
        }
        finally
        {
            canvas.Restore();
        }
    }

    private void DrawSelectionGizmo(SKCanvas canvas, CanvasViewport viewport, Rect2D bounds)
    {
        if (bounds.IsEmpty) return;

        var bl = viewport.WorldToScreen(new Point2D(bounds.MinX, bounds.MinY));
        var tr = viewport.WorldToScreen(new Point2D(bounds.MaxX, bounds.MaxY));
        var rect = new SKRect(bl.X, tr.Y, tr.X, bl.Y);

        canvas.DrawRect(rect, _paints.SelectionDashPaint);

        var topMid = new SKPoint((rect.Left + rect.Right) * 0.5f, rect.Top);
        var rotPx = GetRotateHandleScreenPos(viewport, bounds);
        canvas.DrawLine(topMid.X, topMid.Y, (float)rotPx.X, (float)rotPx.Y, _paints.SelectionLinePaint);

        canvas.DrawCircle((float)rotPx.X, (float)rotPx.Y, 5f, _paints.HandleFill);
        canvas.DrawCircle((float)rotPx.X, (float)rotPx.Y, 5f, _paints.HandleStroke);

        foreach (var h in GetResizeHandleScreenPositions(viewport, bounds))
        {
            var hr = new SKRect((float)h.X - 4f, (float)h.Y - 4f, (float)h.X + 4f, (float)h.Y + 4f);
            canvas.DrawRect(hr, _paints.HandleFill);
            canvas.DrawRect(hr, _paints.HandleStroke);
        }
    }

    private void DrawInteractivePreview(SKCanvas canvas, CanvasViewport viewport, CanvasRenderState state)
    {
        if (state.IsMarquee)
        {
            var a = viewport.WorldToScreen(state.DragStartWorld);
            var b = viewport.WorldToScreen(state.DragCurrentWorld);
            var r = new SKRect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
            canvas.DrawRect(r, _paints.MarqueeFill);
            canvas.DrawRect(r, _paints.MarqueeStroke);
            return;
        }

        if (!state.IsDrawPreview) return;

        var startPx = viewport.WorldToScreen(state.DragStartWorld);
        var currPx = viewport.WorldToScreen(state.DragCurrentWorld);
        if (state.ActiveTool == CanvasTool.Line)
        {
            canvas.DrawLine(startPx, currPx, _paints.DrawPreviewStroke);
            return;
        }

        var rect = new SKRect(
            Math.Min(startPx.X, currPx.X),
            Math.Min(startPx.Y, currPx.Y),
            Math.Max(startPx.X, currPx.X),
            Math.Max(startPx.Y, currPx.Y));

        if (state.ShiftPressed)
        {
            float side = Math.Max(rect.Width, rect.Height);
            rect.Right = state.DragCurrentWorld.X < state.DragStartWorld.X ? startPx.X : startPx.X + side;
            rect.Left = state.DragCurrentWorld.X < state.DragStartWorld.X ? startPx.X - side : startPx.X;
            rect.Bottom = state.DragCurrentWorld.Y < state.DragStartWorld.Y ? startPx.Y + side : startPx.Y;
            rect.Top = state.DragCurrentWorld.Y < state.DragStartWorld.Y ? startPx.Y : startPx.Y - side;
        }

        if (state.ActiveTool == CanvasTool.Ellipse)
            canvas.DrawOval(rect, _paints.DrawPreviewStroke);
        else if (state.ActiveTool == CanvasTool.RoundedRectangle)
        {
            float rad = Math.Min(rect.Width, rect.Height) * 0.15f;
            canvas.DrawRoundRect(rect, rad, rad, _paints.DrawPreviewStroke);
        }
        else
            canvas.DrawRect(rect, _paints.DrawPreviewStroke);
    }

    private void DrawLaserHeadCrosshair(SKCanvas canvas, CanvasViewport viewport, CanvasRenderState state)
    {
        if (state.LaserHeadPosMm == null) return;
        var pt = viewport.WorldToScreen(state.LaserHeadPosMm.Value);
        var paint = state.LaserIsFiring ? _paints.CrosshairFiring : _paints.CrosshairIdle;
        canvas.DrawLine(pt.X - 10, pt.Y, pt.X + 10, pt.Y, paint);
        canvas.DrawLine(pt.X, pt.Y - 10, pt.X, pt.Y + 10, paint);
        canvas.DrawCircle(pt.X, pt.Y, 5f, paint);
    }

    public static Point GetRotateHandleScreenPos(CanvasViewport viewport, Rect2D bounds)
    {
        var topCenter = viewport.WorldToScreen(new Point2D(bounds.Center.X, bounds.MaxY));
        return new Point(topCenter.X, topCenter.Y - 22.0);
    }

    public static void WriteResizeHandleScreenPositions(CanvasViewport viewport, Rect2D b, Span<Point> destination)
    {
        if (destination.Length < 8)
            throw new ArgumentException("Destination span must hold at least 8 points.", nameof(destination));

        var sp0 = viewport.WorldToScreen(new Point2D(b.MinX, b.MinY));
        var sp1 = viewport.WorldToScreen(new Point2D(b.Center.X, b.MinY));
        var sp2 = viewport.WorldToScreen(new Point2D(b.MaxX, b.MinY));
        var sp3 = viewport.WorldToScreen(new Point2D(b.MinX, b.Center.Y));
        var sp4 = viewport.WorldToScreen(new Point2D(b.MaxX, b.Center.Y));
        var sp5 = viewport.WorldToScreen(new Point2D(b.MinX, b.MaxY));
        var sp6 = viewport.WorldToScreen(new Point2D(b.Center.X, b.MaxY));
        var sp7 = viewport.WorldToScreen(new Point2D(b.MaxX, b.MaxY));

        destination[0] = new Point(sp0.X, sp0.Y);
        destination[1] = new Point(sp1.X, sp1.Y);
        destination[2] = new Point(sp2.X, sp2.Y);
        destination[3] = new Point(sp3.X, sp3.Y);
        destination[4] = new Point(sp4.X, sp4.Y);
        destination[5] = new Point(sp5.X, sp5.Y);
        destination[6] = new Point(sp6.X, sp6.Y);
        destination[7] = new Point(sp7.X, sp7.Y);
    }

    public static Point[] GetResizeHandleScreenPositions(CanvasViewport viewport, Rect2D b)
    {
        var result = new Point[8];
        WriteResizeHandleScreenPositions(viewport, b, result);
        return result;
    }

    private static SKMatrix ToSkMatrix(Matrix2D m) =>
        new((float)m.M11, (float)m.M12, (float)m.Tx, (float)m.M21, (float)m.M22, (float)m.Ty, 0f, 0f, 1f);

    private static float ComputeDragStrokeWidth(Matrix2D dragDelta, float selectedStrokeWidth)
    {
        var (dsx, dsy) = dragDelta.GetScaleFactors();
        double scaleMag = Math.Sqrt(Math.Abs(dsx * dsy));
        if (double.IsFinite(scaleMag) && scaleMag > 1e-4)
        {
            float compensated = (float)(selectedStrokeWidth / scaleMag);
            if (float.IsFinite(compensated) && compensated > 0f)
            {
                return compensated;
            }
        }
        return selectedStrokeWidth;
    }

    private static SKColor ParseSkColor(string hex) =>
        SKColor.TryParse(hex, out var c) ? c : DefaultShapeColor;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _shapePathCache.Dispose();
        _toolpathOverlayCache.Dispose();
        _paints.Dispose();
    }
}
