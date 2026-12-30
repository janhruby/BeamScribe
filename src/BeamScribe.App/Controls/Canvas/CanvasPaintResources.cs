using BeamScribe.App.Theme;
using SkiaSharp;

namespace BeamScribe.App.Controls;

internal sealed class CanvasPaintResources : IDisposable
{
    private const int MaxDashEffectCacheEntries = 64;

    private readonly Dictionary<(float DashWorld, float GapWorld), SKPathEffect> _dashEffectCache = new();
    private readonly float[] _dashIntervalsScratch = new float[2];
    private SKPathEffect? _travelDashEffect;
    private float _travelDashZoom;
    private bool _disposed;

    public SKPaint BedFill { get; } = new() { Color = ToolpathPalette.BedFillColor, Style = SKPaintStyle.Fill };
    public SKPaint MinorGrid { get; } = new() { Color = new SKColor(0xDF, 0xE3, 0xE8), StrokeWidth = 1f, Style = SKPaintStyle.Stroke };
    public SKPaint MajorGrid { get; } = new() { Color = new SKColor(0xC5, 0xCB, 0xD3), StrokeWidth = 1f, Style = SKPaintStyle.Stroke };
    public SKPaint BedBorder { get; } = new() { Color = new SKColor(0x6B, 0x72, 0x80), StrokeWidth = 1.5f, Style = SKPaintStyle.Stroke };
    public SKPaint XAxis { get; } = new() { Color = new SKColor(0xDC, 0x26, 0x26), StrokeWidth = 2f };
    public SKPaint YAxis { get; } = new() { Color = new SKColor(0x16, 0xA3, 0x4A), StrokeWidth = 2f };

    public SKPaint ShapeFill { get; } = new() { Style = SKPaintStyle.Fill, IsAntialias = true };
    public SKPaint ShapeStroke { get; } = new() { Style = SKPaintStyle.Stroke, IsAntialias = true };

    public SKPaint TravelPaint { get; }
    public SKPaint CutOverlayPaint { get; } = new() { Color = ToolpathPalette.CutOverlayColor, StrokeWidth = 1.2f, Style = SKPaintStyle.Stroke, IsAntialias = true };
    public SKPaint OverscanOverlayPaint { get; } = new() { Color = ToolpathPalette.OverscanColor, StrokeWidth = 1f, Style = SKPaintStyle.Stroke, IsAntialias = true };

    private readonly SKPathEffect _selectionDashEffect = SKPathEffect.CreateDash(new[] { 5f, 3f }, 0);
    public SKPaint SelectionDashPaint { get; }
    public SKPaint SelectionLinePaint { get; } = new() { Color = new SKColor(0x25, 0x63, 0xEB), StrokeWidth = 1.3f };
    public SKPaint HandleFill { get; } = new() { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = true };
    public SKPaint HandleStroke { get; } = new() { Color = new SKColor(0x25, 0x63, 0xEB), StrokeWidth = 1.5f, Style = SKPaintStyle.Stroke, IsAntialias = true };

    public SKPaint MarqueeFill { get; } = new() { Color = new SKColor(0x3B, 0x82, 0xF6, 40), Style = SKPaintStyle.Fill };
    public SKPaint MarqueeStroke { get; } = new() { Color = new SKColor(0x3B, 0x82, 0xF6), StrokeWidth = 1f, Style = SKPaintStyle.Stroke };
    public SKPaint DrawPreviewStroke { get; } = new() { Color = new SKColor(0x25, 0x63, 0xEB), StrokeWidth = 1.5f, Style = SKPaintStyle.Stroke, IsAntialias = true };

    public SKPaint CrosshairIdle { get; } = new() { Color = new SKColor(0xDC, 0x26, 0x26), StrokeWidth = 1.6f, IsAntialias = true, Style = SKPaintStyle.Stroke };
    public SKPaint CrosshairFiring { get; } = new() { Color = new SKColor(0xEF, 0x44, 0x44), StrokeWidth = 1.6f, IsAntialias = true, Style = SKPaintStyle.Stroke };

    public SKPaint RulerBg { get; } = new() { Color = ToolpathPalette.RulerBackgroundColor, Style = SKPaintStyle.Fill };
    public SKPaint RulerLine { get; } = new() { Color = ToolpathPalette.RulerLineColor, StrokeWidth = 1f };
    public SKPaint RulerText { get; } = new() { Color = new SKColor(0xB8, 0xBF, 0xCC), IsAntialias = true };
    public SKFont RulerFont { get; } = new(SKTypeface.Default, 10f);

    public int CachedDashEffectCount => _dashEffectCache.Count;

    public CanvasPaintResources()
    {
        TravelPaint = new SKPaint
        {
            Color = ToolpathPalette.TravelColor,
            StrokeWidth = 1f,
            Style = SKPaintStyle.Stroke,
            IsAntialias = true
        };
        SelectionDashPaint = new SKPaint
        {
            Color = new SKColor(0x25, 0x63, 0xEB),
            StrokeWidth = 1.3f,
            Style = SKPaintStyle.Stroke,
            PathEffect = _selectionDashEffect
        };
    }

    public SKPathEffect GetOrCreateDashEffect(float dashWorld, float gapWorld)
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

    public void EnsureTravelDashEffect(float zoomF)
    {
        if (_travelDashEffect is not null && _travelDashZoom == zoomF)
        {
            return;
        }

        var nextEffect = ToolpathPalette.CreateTravelDashEffect(zoomF);
        TravelPaint.PathEffect = nextEffect;
        _travelDashEffect?.Dispose();
        _travelDashEffect = nextEffect;
        _travelDashZoom = zoomF;
    }

    private void ClearDashEffectCache()
    {
        ShapeStroke.PathEffect = null;
        foreach (var effect in _dashEffectCache.Values)
        {
            effect.Dispose();
        }
        _dashEffectCache.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        ClearDashEffectCache();
        BedFill.Dispose();
        MinorGrid.Dispose();
        MajorGrid.Dispose();
        BedBorder.Dispose();
        XAxis.Dispose();
        YAxis.Dispose();
        ShapeFill.Dispose();
        ShapeStroke.Dispose();
        TravelPaint.PathEffect = null;
        _travelDashEffect?.Dispose();
        _travelDashEffect = null;
        TravelPaint.Dispose();
        CutOverlayPaint.Dispose();
        OverscanOverlayPaint.Dispose();
        _selectionDashEffect.Dispose();
        SelectionDashPaint.Dispose();
        SelectionLinePaint.Dispose();
        HandleFill.Dispose();
        HandleStroke.Dispose();
        MarqueeFill.Dispose();
        MarqueeStroke.Dispose();
        DrawPreviewStroke.Dispose();
        CrosshairIdle.Dispose();
        CrosshairFiring.Dispose();
        RulerBg.Dispose();
        RulerLine.Dispose();
        RulerText.Dispose();
        RulerFont.Dispose();
    }
}
