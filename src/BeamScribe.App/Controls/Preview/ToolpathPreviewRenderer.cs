using BeamScribe.App.Theme;
using BeamScribe.Core.Toolpath;
using SkiaSharp;

namespace BeamScribe.App.Views;

internal sealed class ToolpathPreviewRenderer : IDisposable
{
    public static readonly SKColor DefaultCutColor = ToolpathPalette.DefaultCutColor;

    private readonly ToolpathPreviewPathCache _pathCache = new();
    private readonly SKPaint _bedFill = new() { Color = ToolpathPalette.BedFillColor, Style = SKPaintStyle.Fill };
    private readonly SKPaint _bedStroke = new() { Color = new SKColor(0x6B, 0x72, 0x80), StrokeWidth = 1f, Style = SKPaintStyle.Stroke };
    private readonly SKPathEffect _travelDashEffect = ToolpathPalette.CreateTravelDashEffect();
    private readonly SKPaint _travelPaint;
    private readonly SKPaint _overscanPaint = new()
    {
        Color = ToolpathPalette.OverscanColor,
        StrokeWidth = 1f,
        Style = SKPaintStyle.Stroke,
        IsAntialias = true
    };
    private readonly SKPaint _cutPaint = new()
    {
        Color = DefaultCutColor,
        StrokeWidth = 1.5f,
        Style = SKPaintStyle.Stroke,
        IsAntialias = true
    };
    private readonly SKPaint _headPaint = new()
    {
        Color = new SKColor(0xEF, 0x44, 0x44),
        Style = SKPaintStyle.Fill,
        IsAntialias = true
    };

    private bool _disposed;

    public ToolpathPreviewRenderer()
    {
        _travelPaint = new SKPaint
        {
            Color = ToolpathPalette.TravelColor,
            StrokeWidth = 1f,
            Style = SKPaintStyle.Stroke,
            PathEffect = _travelDashEffect,
            IsAntialias = true
        };
    }

    public static Dictionary<Guid, SKColor> ParseLayerColors(IReadOnlyDictionary<Guid, string> layerColors)
    {
        var parsed = new Dictionary<Guid, SKColor>(layerColors.Count);
        foreach (var (layerId, hex) in layerColors)
        {
            parsed[layerId] = ParseLayerColor(hex);
        }
        return parsed;
    }

    public static SKColor ParseLayerColor(string? hex) =>
        !string.IsNullOrWhiteSpace(hex) && SKColor.TryParse(hex, out var col)
            ? col
            : DefaultCutColor;

    public void Render(
        SKCanvas canvas,
        int pixelWidth,
        float viewWidth,
        float viewHeight,
        double bedWidthMm,
        double bedHeightMm,
        IReadOnlyList<ToolpathMove> moves,
        int scrubMoveIndex,
        IReadOnlyDictionary<Guid, SKColor> layerColors)
    {
        if (_disposed) return;

        canvas.Clear(new SKColor(0x18, 0x19, 0x1C));

        double dpiX = viewWidth > 0 ? pixelWidth / (double)viewWidth : 1.0;
        canvas.Save();
        canvas.Scale((float)dpiX, (float)dpiX);

        if (viewWidth < 20 || viewHeight < 20)
        {
            canvas.Restore();
            return;
        }

        double bedW = Math.Max(10, bedWidthMm);
        double bedH = Math.Max(10, bedHeightMm);
        const double margin = 24.0;
        double zoom = Math.Min((viewWidth - 2 * margin) / bedW, (viewHeight - 2 * margin) / bedH);
        double ox = (viewWidth - bedW * zoom) * 0.5;
        double oy = (viewHeight - bedH * zoom) * 0.5 + bedH * zoom;

        var bl = new SKPoint((float)ox, (float)oy);
        var tr = new SKPoint((float)(ox + bedW * zoom), (float)(oy - bedH * zoom));
        var bedRect = new SKRect(bl.X, tr.Y, tr.X, bl.Y);
        canvas.DrawRect(bedRect, _bedFill);
        canvas.DrawRect(bedRect, _bedStroke);

        _pathCache.Update(moves, scrubMoveIndex, viewWidth, viewHeight, bedW, bedH, layerColors);

        if (_pathCache.TravelPath is { IsEmpty: false } travelPath)
        {
            canvas.DrawPath(travelPath, _travelPaint);
        }

        if (_pathCache.OverscanPath is { IsEmpty: false } overscanPath)
        {
            canvas.DrawPath(overscanPath, _overscanPaint);
        }

        foreach (var (color, path) in _pathCache.CutPathsByColor)
        {
            if (path is null || path.IsEmpty) continue;
            _cutPaint.Color = color;
            canvas.DrawPath(path, _cutPaint);
        }

        if (_pathCache.HeadPoint.HasValue)
        {
            canvas.DrawCircle(_pathCache.HeadPoint.Value, 4.5f, _headPaint);
        }

        canvas.Restore();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _pathCache.Dispose();
        _bedFill.Dispose();
        _bedStroke.Dispose();
        _travelPaint.Dispose();
        _travelDashEffect.Dispose();
        _overscanPaint.Dispose();
        _cutPaint.Dispose();
        _headPaint.Dispose();
    }
}
