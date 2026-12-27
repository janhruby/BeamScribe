using System.Globalization;
using System.Windows;
using BeamScribe.App.Theme;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;
using SkiaSharp;

namespace BeamScribe.App.Controls;

public sealed record CanvasRenderState(
    LaserDocument Document,
    MachineProfile Machine,
    IReadOnlySet<Guid> SelectedIds,
    Rect2D SelectionBounds,
    bool ShowToolpathOverlay,
    ToolpathJob? ToolpathOverlay,
    Point2D? LaserHeadPosMm,
    bool LaserIsFiring,
    bool IsMarquee,
    bool IsDrawPreview,
    CanvasTool ActiveTool,
    Point2D DragStartWorld,
    Point2D DragCurrentWorld,
    bool ShiftPressed,
    Matrix2D? DragDeltaMatrix = null);

public sealed class CanvasRenderer : IDisposable
{
    private static readonly SKColor DefaultShapeColor = new(0x25, 0x63, 0xEB);
    internal const int LeafPathEvictionThresholdFrames = 120;
    private const int MaxDashEffectCacheEntries = 64;

    private readonly record struct CachedLayerRenderInfo(LaserLayer Layer, SKColor Color);

    private sealed class CachedLeafPath
    {
        public IReadOnlyList<Polyline2D> Polylines;
        public SKPath Path;
        public long LastSeenFrame;

        public CachedLeafPath(IReadOnlyList<Polyline2D> polylines, SKPath path, long lastSeenFrame)
        {
            Polylines = polylines;
            Path = path;
            LastSeenFrame = lastSeenFrame;
        }
    }

    private readonly SKPaint _bedFill = new() { Color = ToolpathPalette.BedFillColor, Style = SKPaintStyle.Fill };
    private readonly SKPaint _minorGrid = new() { Color = new SKColor(0xDF, 0xE3, 0xE8), StrokeWidth = 1f, Style = SKPaintStyle.Stroke };
    private readonly SKPaint _majorGrid = new() { Color = new SKColor(0xC5, 0xCB, 0xD3), StrokeWidth = 1f, Style = SKPaintStyle.Stroke };
    private readonly SKPaint _bedBorder = new() { Color = new SKColor(0x6B, 0x72, 0x80), StrokeWidth = 1.5f, Style = SKPaintStyle.Stroke };
    private readonly SKPaint _xAxis = new() { Color = new SKColor(0xDC, 0x26, 0x26), StrokeWidth = 2f };
    private readonly SKPaint _yAxis = new() { Color = new SKColor(0x16, 0xA3, 0x4A), StrokeWidth = 2f };

    private readonly SKPaint _shapeFill = new() { Style = SKPaintStyle.Fill, IsAntialias = true };
    private readonly SKPaint _shapeStroke = new() { Style = SKPaintStyle.Stroke, IsAntialias = true };

    private SKPathEffect? _travelDashEffect;
    private float _travelDashZoom;
    private readonly SKPaint _travelPaint;
    private readonly SKPaint _cutOverlayPaint = new() { Color = ToolpathPalette.CutOverlayColor, StrokeWidth = 1.2f, Style = SKPaintStyle.Stroke, IsAntialias = true };
    private readonly SKPaint _overscanOverlayPaint = new() { Color = ToolpathPalette.OverscanColor, StrokeWidth = 1f, Style = SKPaintStyle.Stroke, IsAntialias = true };

    private readonly SKPathEffect _selectionDashEffect = SKPathEffect.CreateDash(new[] { 5f, 3f }, 0);
    private readonly SKPaint _selectionDashPaint;
    private readonly SKPaint _selectionLinePaint = new() { Color = new SKColor(0x25, 0x63, 0xEB), StrokeWidth = 1.3f };
    private readonly SKPaint _handleFill = new() { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = true };
    private readonly SKPaint _handleStroke = new() { Color = new SKColor(0x25, 0x63, 0xEB), StrokeWidth = 1.5f, Style = SKPaintStyle.Stroke, IsAntialias = true };

    private readonly SKPaint _marqueeFill = new() { Color = new SKColor(0x3B, 0x82, 0xF6, 40), Style = SKPaintStyle.Fill };
    private readonly SKPaint _marqueeStroke = new() { Color = new SKColor(0x3B, 0x82, 0xF6), StrokeWidth = 1f, Style = SKPaintStyle.Stroke };
    private readonly SKPaint _drawPreviewStroke = new() { Color = new SKColor(0x25, 0x63, 0xEB), StrokeWidth = 1.5f, Style = SKPaintStyle.Stroke, IsAntialias = true };

    private readonly SKPaint _crosshairIdle = new() { Color = new SKColor(0xDC, 0x26, 0x26), StrokeWidth = 1.6f, IsAntialias = true, Style = SKPaintStyle.Stroke };
    private readonly SKPaint _crosshairFiring = new() { Color = new SKColor(0xEF, 0x44, 0x44), StrokeWidth = 1.6f, IsAntialias = true, Style = SKPaintStyle.Stroke };

    private readonly SKPaint _rulerBg = new() { Color = ToolpathPalette.RulerBackgroundColor, Style = SKPaintStyle.Fill };
    private readonly SKPaint _rulerLine = new() { Color = ToolpathPalette.RulerLineColor, StrokeWidth = 1f };
    private readonly SKPaint _rulerText = new() { Color = new SKColor(0xB8, 0xBF, 0xCC), IsAntialias = true };
    private readonly SKFont _rulerFont = new(SKTypeface.Default, 10f);
    private readonly SKPathBuilder _pathBuilder = new();
    private readonly Dictionary<Guid, CachedLayerRenderInfo> _layerMap = new();
    private readonly Dictionary<ShapeItem, CachedLeafPath> _leafPathCache = new(ReferenceEqualityComparer.Instance);
    private readonly List<ShapeItem> _evictScratch = new();
    private readonly Dictionary<(float DashWorld, float GapWorld), SKPathEffect> _dashEffectCache = new();
    private readonly float[] _dashIntervalsScratch = new float[2];
    private readonly ToolpathOverlayPathCache _toolpathOverlayCache = new();
    private LaserDocument? _cachedDocument;
    private long _frameNumber;
    private bool _disposed;

    internal const int MaxGridLinesPerAxis = 2_000;

    internal int LastDrawnLeafCount { get; private set; }
    internal int LastCulledShapeCount { get; private set; }
    internal int LastRebuiltPathCount { get; private set; }
    internal int CachedLeafPathCount => _leafPathCache.Count;
    internal int CachedDashEffectCount => _dashEffectCache.Count;
    internal int LastDrawnGridLineCount { get; private set; }
    internal int ToolpathOverlayRebuildCount => _toolpathOverlayCache.RebuildCount;
    internal bool HasCachedToolpathOverlay => _toolpathOverlayCache.HasCachedPaths;

    public CanvasRenderer()
    {
        _travelPaint = new SKPaint
        {
            Color = ToolpathPalette.TravelColor,
            StrokeWidth = 1f,
            Style = SKPaintStyle.Stroke,
            IsAntialias = true
        };
        _selectionDashPaint = new SKPaint
        {
            Color = new SKColor(0x25, 0x63, 0xEB),
            StrokeWidth = 1.3f,
            Style = SKPaintStyle.Stroke,
            PathEffect = _selectionDashEffect
        };
    }

    public void Render(SKCanvas canvas, int pixelWidth, float viewW, float viewH, CanvasViewport viewport, CanvasRenderState state)
    {
        canvas.Clear(new SKColor(0x1C, 0x1C, 0x1C));

        double dpiX = viewW > 0 ? pixelWidth / (double)viewW : 1.0;
        canvas.Save();
        canvas.Scale((float)dpiX, (float)dpiX);

        canvas.Save();
        canvas.ClipRect(new SKRect(CanvasViewport.RulerPx, CanvasViewport.RulerPx, viewW, viewH));
        DrawWorkBed(canvas, viewport, viewW, viewH, state.Machine);
        DrawShapes(canvas, viewport, viewW, viewH, state.Document, state.SelectedIds, state.DragDeltaMatrix);
        DrawToolpathOverlay(canvas, viewport, state);
        DrawSelectionGizmo(canvas, viewport, state.SelectionBounds);
        DrawInteractivePreview(canvas, viewport, state);
        DrawLaserHeadCrosshair(canvas, viewport, state);
        canvas.Restore();

        DrawRulers(canvas, viewW, viewH, viewport);
        canvas.Restore();
    }

    private void DrawWorkBed(SKCanvas canvas, CanvasViewport viewport, float viewW, float viewH, MachineProfile machine)
    {
        LastDrawnGridLineCount = 0;

        double workW = MachineProfileLimits.ClampWorkAreaMm(machine.WorkAreaWidthMm);
        double workH = MachineProfileLimits.ClampWorkAreaMm(machine.WorkAreaHeightMm);

        var bl = viewport.WorldToScreen(new Point2D(0, 0));
        var tr = viewport.WorldToScreen(new Point2D(workW, workH));
        var bedRect = new SKRect(bl.X, tr.Y, tr.X, bl.Y);

        canvas.DrawRect(bedRect, _bedFill);

        if (viewport.ShowGrid &&
            double.IsFinite(viewport.GridSpacingMm) &&
            viewport.GridSpacingMm > 0 &&
            double.IsFinite(viewport.Zoom) &&
            viewport.Zoom > 0)
        {
            var visibleWorldBounds = ComputeVisibleWorldBounds(viewport, viewW, viewH);
            if (!visibleWorldBounds.IsEmpty)
            {
                double step = Math.Max(0.001, viewport.GridSpacingMm);
                double minStep = 8.0 / viewport.Zoom;
                if (step < minStep)
                {
                    double pow = Math.Ceiling(Math.Log2(minStep / step));
                    step *= Math.Pow(2.0, pow);
                }

                if (double.IsFinite(step) && step > 0)
                {
                    double minX = Math.Max(0.0, visibleWorldBounds.MinX);
                    double maxX = Math.Min(workW, visibleWorldBounds.MaxX);
                    if (minX <= maxX)
                    {
                        long startIdx = Math.Max(0L, (long)Math.Floor(minX / step));
                        long maxWorkIdx = (long)Math.Floor((workW + 1e-4) / step);
                        long endIdx = Math.Min(maxWorkIdx, (long)Math.Ceiling(maxX / step));
                        int drawnX = 0;
                        for (long idx = startIdx; idx <= endIdx && drawnX < MaxGridLinesPerAxis; idx++, drawnX++)
                        {
                            double x = idx * step;
                            if (x > workW + 1e-4) break;
                            float sx = viewport.WorldToScreen(new Point2D(x, 0)).X;
                            canvas.DrawLine(sx, bedRect.Top, sx, bedRect.Bottom, (idx % 5 == 0) ? _majorGrid : _minorGrid);
                        }
                        LastDrawnGridLineCount += drawnX;
                    }

                    double minY = Math.Max(0.0, visibleWorldBounds.MinY);
                    double maxY = Math.Min(workH, visibleWorldBounds.MaxY);
                    if (minY <= maxY)
                    {
                        long startIdx = Math.Max(0L, (long)Math.Floor(minY / step));
                        long maxWorkIdx = (long)Math.Floor((workH + 1e-4) / step);
                        long endIdx = Math.Min(maxWorkIdx, (long)Math.Ceiling(maxY / step));
                        int drawnY = 0;
                        for (long idx = startIdx; idx <= endIdx && drawnY < MaxGridLinesPerAxis; idx++, drawnY++)
                        {
                            double y = idx * step;
                            if (y > workH + 1e-4) break;
                            float sy = viewport.WorldToScreen(new Point2D(0, y)).Y;
                            canvas.DrawLine(bedRect.Left, sy, bedRect.Right, sy, (idx % 5 == 0) ? _majorGrid : _minorGrid);
                        }
                        LastDrawnGridLineCount += drawnY;
                    }
                }
            }
        }

        canvas.DrawRect(bedRect, _bedBorder);

        float axisLen = (float)Math.Min(25.0 * viewport.Zoom, 45.0);
        canvas.DrawLine(bl.X, bl.Y, bl.X + axisLen, bl.Y, _xAxis);
        canvas.DrawLine(bl.X, bl.Y, bl.X, bl.Y - axisLen, _yAxis);
    }

    internal static Rect2D ComputeVisibleWorldBounds(CanvasViewport viewport, float viewW, float viewH)
    {
        if (viewW <= CanvasViewport.RulerPx || viewH <= CanvasViewport.RulerPx)
            return Rect2D.Empty;

        var bl = viewport.ScreenToWorld(new Point(CanvasViewport.RulerPx, viewH));
        var tr = viewport.ScreenToWorld(new Point(viewW, CanvasViewport.RulerPx));
        double marginMm = Math.Max(1.0, 4.0 / Math.Max(viewport.Zoom, 1e-6));
        return Rect2D.FromMinMax(
            Math.Min(bl.X, tr.X),
            Math.Min(bl.Y, tr.Y),
            Math.Max(bl.X, tr.X),
            Math.Max(bl.Y, tr.Y)).Inflate(marginMm);
    }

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
        LastRebuiltPathCount = 0;

        if (!ReferenceEquals(_cachedDocument, doc))
        {
            ClearLeafPathCache();
            _cachedDocument = doc;
        }

        double zoom = viewport.Zoom;
        if (!double.IsFinite(zoom) || zoom <= 0.0) return;
        float zoomF = (float)zoom;
        float panXF = (float)viewport.PanX;
        float panYF = (float)viewport.PanY;
        if (!float.IsFinite(zoomF) || zoomF <= 0f || !float.IsFinite(panXF) || !float.IsFinite(panYF)) return;

        var visibleWorldBounds = ComputeVisibleWorldBounds(viewport, viewW, viewH);
        if (visibleWorldBounds.IsEmpty) return;

        _frameNumber++;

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
        SKMatrix skDragDelta = SKMatrix.Identity;
        float dragStrokeWidth = selectedStrokeWidth;
        if (hasDragDelta)
        {
            skDragDelta = new SKMatrix(
                (float)dragDelta.M11,
                (float)dragDelta.M12,
                (float)dragDelta.Tx,
                (float)dragDelta.M21,
                (float)dragDelta.M22,
                (float)dragDelta.Ty,
                0f,
                0f,
                1f);

            var (dsx, dsy) = dragDelta.GetScaleFactors();
            double scaleMag = Math.Sqrt(Math.Abs(dsx * dsy));
            if (double.IsFinite(scaleMag) && scaleMag > 1e-4)
            {
                float compensated = (float)(selectedStrokeWidth / scaleMag);
                if (float.IsFinite(compensated) && compensated > 0f)
                {
                    dragStrokeWidth = compensated;
                }
            }
        }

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

                        bool isFill = layer?.Mode == LaserOperationMode.Fill;

                        var polys = leaf.GetCachedWorldPolylines(worldTransform, renderToleranceMm);
                        if (polys.Count == 0) continue;

                        LastDrawnLeafCount++;

                        var skPath = GetOrBuildWorldPath(leaf, polys);
                        if (isFill)
                        {
                            _shapeFill.Color = color.WithAlpha(65);
                            canvas.DrawPath(skPath, _shapeFill);
                        }

                        _shapeStroke.Color = color;
                        _shapeStroke.StrokeWidth = applyDragDelta ? dragStrokeWidth : (isSelected ? selectedStrokeWidth : normalStrokeWidth);
                        bool isDashed = layer?.Mode == LaserOperationMode.Dashed;
                        if (isDashed)
                        {
                            double dashMm = Math.Max(DashedPathGenerator.MinDashLengthMm, double.IsFinite(layer!.DashLengthMm) ? layer.DashLengthMm : 3.0);
                            double gapMm = double.IsFinite(layer.DashGapMm) ? Math.Max(0.0, layer.DashGapMm) : 0.0;
                            if (gapMm > 1e-4)
                            {
                                float dashWorld = Math.Max(minDashWorld, (float)dashMm);
                                float gapWorld = Math.Max(minDashWorld, (float)gapMm);
                                if (float.IsFinite(dashWorld) && float.IsFinite(gapWorld) && dashWorld > 0f && gapWorld > 0f)
                                {
                                    _shapeStroke.PathEffect = GetOrCreateDashEffect(dashWorld, gapWorld);
                                    try
                                    {
                                        canvas.DrawPath(skPath, _shapeStroke);
                                    }
                                    finally
                                    {
                                        _shapeStroke.PathEffect = null;
                                    }
                                }
                                else
                                {
                                    canvas.DrawPath(skPath, _shapeStroke);
                                }
                            }
                            else
                            {
                                canvas.DrawPath(skPath, _shapeStroke);
                            }
                        }
                        else
                        {
                            canvas.DrawPath(skPath, _shapeStroke);
                        }
                    }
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
            _shapeStroke.PathEffect = null;
            canvas.Restore();
        }

        if (_leafPathCache.Count > LastDrawnLeafCount)
        {
            EvictStaleLeafPaths();
        }
    }

    private SKPath GetOrBuildWorldPath(ShapeItem leaf, IReadOnlyList<Polyline2D> polys)
    {
        if (_leafPathCache.TryGetValue(leaf, out var cached))
        {
            cached.LastSeenFrame = _frameNumber;
            if (ReferenceEquals(cached.Polylines, polys))
            {
                return cached.Path;
            }

            var rebuiltPath = BuildWorldPath(polys);
            cached.Path.Dispose();
            cached.Path = rebuiltPath;
            cached.Polylines = polys;
            LastRebuiltPathCount++;
            return rebuiltPath;
        }

        var path = BuildWorldPath(polys);
        _leafPathCache[leaf] = new CachedLeafPath(polys, path, _frameNumber);
        LastRebuiltPathCount++;
        return path;
    }

    private SKPath BuildWorldPath(IReadOnlyList<Polyline2D> polys)
    {
        _pathBuilder.Reset();
        for (int p = 0; p < polys.Count; p++)
        {
            var poly = polys[p];
            var pts = poly.Points;
            if (pts.Count < 2) continue;
            var first = pts[0];
            _pathBuilder.MoveTo((float)first.X, (float)first.Y);
            for (int i = 1; i < pts.Count; i++)
            {
                var pt = pts[i];
                _pathBuilder.LineTo((float)pt.X, (float)pt.Y);
            }
            if (poly.IsClosed) _pathBuilder.Close();
        }

        var skPath = _pathBuilder.Detach();
        skPath.FillType = SKPathFillType.EvenOdd;
        return skPath;
    }

    private SKPathEffect GetOrCreateDashEffect(float dashWorld, float gapWorld)
    {
        var key = (dashWorld, gapWorld);
        if (_dashEffectCache.TryGetValue(key, out var effect))
        {
            return effect;
        }

        if (_dashEffectCache.Count >= MaxDashEffectCacheEntries)
        {
            ClearDashEffectCache();
        }

        _dashIntervalsScratch[0] = dashWorld;
        _dashIntervalsScratch[1] = gapWorld;
        effect = SKPathEffect.CreateDash(_dashIntervalsScratch, 0f);
        _dashEffectCache[key] = effect;
        return effect;
    }

    private void EvictStaleLeafPaths()
    {
        _evictScratch.Clear();
        foreach (var (leaf, entry) in _leafPathCache)
        {
            if (_frameNumber - entry.LastSeenFrame >= LeafPathEvictionThresholdFrames)
            {
                _evictScratch.Add(leaf);
            }
        }

        for (int i = 0; i < _evictScratch.Count; i++)
        {
            var leaf = _evictScratch[i];
            if (_leafPathCache.Remove(leaf, out var entry))
            {
                entry.Path.Dispose();
            }
        }
        _evictScratch.Clear();
    }

    private void ClearLeafPathCache()
    {
        foreach (var entry in _leafPathCache.Values)
        {
            entry.Path.Dispose();
        }
        _leafPathCache.Clear();
    }

    private void ClearDashEffectCache()
    {
        _shapeStroke.PathEffect = null;
        foreach (var effect in _dashEffectCache.Values)
        {
            effect.Dispose();
        }
        _dashEffectCache.Clear();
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
        if (travelPath is null && overscanPath is null && cutPath is null)
        {
            return;
        }

        if (_travelDashEffect is null || _travelDashZoom != zoomF)
        {
            var nextEffect = ToolpathPalette.CreateTravelDashEffect(zoomF);
            _travelPaint.PathEffect = nextEffect;
            _travelDashEffect?.Dispose();
            _travelDashEffect = nextEffect;
            _travelDashZoom = zoomF;
        }

        _travelPaint.StrokeWidth = 1f / zoomF;
        _overscanOverlayPaint.StrokeWidth = 1f / zoomF;
        _cutOverlayPaint.StrokeWidth = 1.2f / zoomF;

        canvas.Save();
        canvas.Translate(panXF, panYF);
        canvas.Scale(zoomF, -zoomF);
        try
        {
            if (travelPath is { IsEmpty: false })
            {
                canvas.DrawPath(travelPath, _travelPaint);
            }

            if (overscanPath is { IsEmpty: false })
            {
                canvas.DrawPath(overscanPath, _overscanOverlayPaint);
            }

            if (cutPath is { IsEmpty: false })
            {
                canvas.DrawPath(cutPath, _cutOverlayPaint);
            }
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

        canvas.DrawRect(rect, _selectionDashPaint);

        var topMid = new SKPoint((rect.Left + rect.Right) * 0.5f, rect.Top);
        var rotPx = GetRotateHandleScreenPos(viewport, bounds);
        canvas.DrawLine(topMid.X, topMid.Y, (float)rotPx.X, (float)rotPx.Y, _selectionLinePaint);

        canvas.DrawCircle((float)rotPx.X, (float)rotPx.Y, 5f, _handleFill);
        canvas.DrawCircle((float)rotPx.X, (float)rotPx.Y, 5f, _handleStroke);

        foreach (var h in GetResizeHandleScreenPositions(viewport, bounds))
        {
            var hr = new SKRect((float)h.X - 4f, (float)h.Y - 4f, (float)h.X + 4f, (float)h.Y + 4f);
            canvas.DrawRect(hr, _handleFill);
            canvas.DrawRect(hr, _handleStroke);
        }
    }

    private void DrawInteractivePreview(SKCanvas canvas, CanvasViewport viewport, CanvasRenderState state)
    {
        if (state.IsMarquee)
        {
            var a = viewport.WorldToScreen(state.DragStartWorld);
            var b = viewport.WorldToScreen(state.DragCurrentWorld);
            var r = new SKRect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
            canvas.DrawRect(r, _marqueeFill);
            canvas.DrawRect(r, _marqueeStroke);
        }
        else if (state.IsDrawPreview)
        {
            var a = viewport.WorldToScreen(state.DragStartWorld);
            var b = viewport.WorldToScreen(state.DragCurrentWorld);

            if (state.ActiveTool == CanvasTool.Line)
            {
                canvas.DrawLine(a, b, _drawPreviewStroke);
                return;
            }

            var r = new SKRect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
            if (state.ShiftPressed)
            {
                float side = Math.Max(r.Width, r.Height);
                r.Right = state.DragCurrentWorld.X < state.DragStartWorld.X ? a.X : a.X + side;
                r.Left = state.DragCurrentWorld.X < state.DragStartWorld.X ? a.X - side : a.X;
                r.Bottom = state.DragCurrentWorld.Y < state.DragStartWorld.Y ? a.Y + side : a.Y;
                r.Top = state.DragCurrentWorld.Y < state.DragStartWorld.Y ? a.Y : a.Y - side;
            }

            if (state.ActiveTool == CanvasTool.Ellipse)
                canvas.DrawOval(r, _drawPreviewStroke);
            else if (state.ActiveTool == CanvasTool.RoundedRectangle)
            {
                float rad = Math.Min(r.Width, r.Height) * 0.15f;
                canvas.DrawRoundRect(r, rad, rad, _drawPreviewStroke);
            }
            else
                canvas.DrawRect(r, _drawPreviewStroke);
        }
    }

    private void DrawLaserHeadCrosshair(SKCanvas canvas, CanvasViewport viewport, CanvasRenderState state)
    {
        if (state.LaserHeadPosMm == null) return;
        var pt = viewport.WorldToScreen(state.LaserHeadPosMm.Value);
        var paint = state.LaserIsFiring ? _crosshairFiring : _crosshairIdle;
        canvas.DrawLine(pt.X - 10, pt.Y, pt.X + 10, pt.Y, paint);
        canvas.DrawLine(pt.X, pt.Y - 10, pt.X, pt.Y + 10, paint);
        canvas.DrawCircle(pt.X, pt.Y, 5f, paint);
    }

    private void DrawRulers(SKCanvas canvas, float viewW, float viewH, CanvasViewport viewport)
    {
        float ruler = CanvasViewport.RulerPx;
        canvas.DrawRect(new SKRect(0, 0, viewW, ruler), _rulerBg);
        canvas.DrawRect(new SKRect(0, 0, ruler, viewH), _rulerBg);
        canvas.DrawLine(ruler, ruler, viewW, ruler, _rulerLine);
        canvas.DrawLine(ruler, ruler, ruler, viewH, _rulerLine);

        double stepMm = viewport.PickRulerStepMm();
        double minWorldX = viewport.ScreenToWorld(new Point(ruler, 0)).X;
        double maxWorldX = viewport.ScreenToWorld(new Point(viewW, 0)).X;
        double startX = Math.Floor(minWorldX / stepMm) * stepMm;

        for (double x = startX; x <= maxWorldX; x += stepMm)
        {
            float sx = viewport.WorldToScreen(new Point2D(x, 0)).X;
            if (sx < ruler) continue;
            canvas.DrawLine(sx, ruler - 6, sx, ruler, _rulerLine);
            canvas.DrawText(x.ToString("0", CultureInfo.InvariantCulture), sx + 2, ruler - 8, SKTextAlign.Left, _rulerFont, _rulerText);
        }

        double minWorldY = viewport.ScreenToWorld(new Point(0, viewH)).Y;
        double maxWorldY = viewport.ScreenToWorld(new Point(0, ruler)).Y;
        double startY = Math.Floor(minWorldY / stepMm) * stepMm;

        for (double y = startY; y <= maxWorldY; y += stepMm)
        {
            float sy = viewport.WorldToScreen(new Point2D(0, y)).Y;
            if (sy < ruler) continue;
            canvas.DrawLine(ruler - 6, sy, ruler, sy, _rulerLine);
            canvas.Save();
            canvas.Translate(ruler - 8, sy - 2);
            canvas.RotateDegrees(-90);
            canvas.DrawText(y.ToString("0", CultureInfo.InvariantCulture), 0, 0, SKTextAlign.Left, _rulerFont, _rulerText);
            canvas.Restore();
        }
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

    private static SKColor ParseSkColor(string hex)
    {
        return SKColor.TryParse(hex, out var c) ? c : DefaultShapeColor;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        ClearLeafPathCache();
        ClearDashEffectCache();
        _toolpathOverlayCache.Dispose();
        _cachedDocument = null;
        _pathBuilder.Dispose();

        _bedFill.Dispose();
        _minorGrid.Dispose();
        _majorGrid.Dispose();
        _bedBorder.Dispose();
        _xAxis.Dispose();
        _yAxis.Dispose();
        _shapeFill.Dispose();
        _shapeStroke.Dispose();
        _travelPaint.PathEffect = null;
        _travelDashEffect?.Dispose();
        _travelDashEffect = null;
        _travelPaint.Dispose();
        _cutOverlayPaint.Dispose();
        _overscanOverlayPaint.Dispose();
        _selectionDashEffect.Dispose();
        _selectionDashPaint.Dispose();
        _selectionLinePaint.Dispose();
        _handleFill.Dispose();
        _handleStroke.Dispose();
        _marqueeFill.Dispose();
        _marqueeStroke.Dispose();
        _drawPreviewStroke.Dispose();
        _crosshairIdle.Dispose();
        _crosshairFiring.Dispose();
        _rulerBg.Dispose();
        _rulerLine.Dispose();
        _rulerText.Dispose();
        _rulerFont.Dispose();
    }
}

internal sealed class ToolpathOverlayPathCache : IDisposable
{
    private readonly SkiaSegmentPathBucket _travelBucket = new();
    private readonly SkiaSegmentPathBucket _overscanBucket = new();
    private readonly SkiaSegmentPathBucket _cutBucket = new();
    private ToolpathJob? _cachedJob;
    private int _cachedMoveCount;
    private bool _disposed;

    public SKPath? TravelPath => _travelBucket.GetPath();
    public SKPath? OverscanPath => _overscanBucket.GetPath();
    public SKPath? CutPath => _cutBucket.GetPath();
    public int CachedMoveCount => _cachedMoveCount;
    public int RebuildCount { get; private set; }
    public bool HasCachedPaths => _travelBucket.HasSegments || _overscanBucket.HasSegments || _cutBucket.HasSegments;

    public void Update(ToolpathJob job)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(job);

        int moveCount = job.Moves.Count;
        if (ReferenceEquals(_cachedJob, job) && _cachedMoveCount == moveCount)
        {
            return;
        }

        Reset();
        _cachedJob = job;
        _cachedMoveCount = moveCount;

        if (moveCount == 0)
        {
            return;
        }

        RebuildCount++;
        var moves = job.Moves;
        for (int i = 0; i < moveCount; i++)
        {
            var move = moves[i];
            var a = new SKPoint((float)move.Start.X, (float)move.Start.Y);
            var b = new SKPoint((float)move.End.X, (float)move.End.Y);
            if (move.IsTravel)
            {
                _travelBucket.AddSegment(a, b);
            }
            else if (move.IsOverscan)
            {
                _overscanBucket.AddSegment(a, b);
            }
            else
            {
                _cutBucket.AddSegment(a, b);
            }
        }
    }

    public void Reset()
    {
        if (_disposed) return;
        if (_cachedJob is null && _cachedMoveCount == 0 && !HasCachedPaths) return;

        _travelBucket.Reset();
        _overscanBucket.Reset();
        _cutBucket.Reset();
        _cachedJob = null;
        _cachedMoveCount = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _travelBucket.Dispose();
        _overscanBucket.Dispose();
        _cutBucket.Dispose();
        _cachedJob = null;
        _cachedMoveCount = 0;
    }
}
