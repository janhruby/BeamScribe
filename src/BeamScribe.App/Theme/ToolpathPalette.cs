using SkiaSharp;

namespace BeamScribe.App.Theme;

public static class ToolpathPalette
{
    public static readonly SKColor BedFillColor = new(0xF4, 0xF5, 0xF7);
    public static readonly SKColor TravelColor = new(0xB9, 0x1C, 0x1C, 0xD9);
    public static readonly SKColor OverscanColor = new(0x4B, 0x55, 0x63, 0xE6);
    public static readonly SKColor CutOverlayColor = new(0x0F, 0x76, 0x6E, 0xE6);
    public static readonly SKColor DefaultCutColor = new(0x25, 0x63, 0xEB);
    public static readonly SKColor RulerBackgroundColor = new(0x27, 0x27, 0x27);
    public static readonly SKColor RulerLineColor = new(0x8A, 0x92, 0xA3);

    public const float TravelDashLengthPx = 4f;

    public static SKPathEffect CreateTravelDashEffect() => CreateTravelDashEffect(1f);

    public static SKPathEffect CreateTravelDashEffect(float scale)
    {
        if (!float.IsFinite(scale) || scale <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "Scale must be finite and positive.");
        }

        float interval = TravelDashLengthPx / scale;
        if (!float.IsFinite(interval) || interval <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "Scaled dash interval must be finite and positive.");
        }

        return SKPathEffect.CreateDash(new[] { interval, interval }, 0f);
    }
}
