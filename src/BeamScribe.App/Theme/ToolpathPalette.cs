using SkiaSharp;

namespace BeamScribe.App.Theme;

public static class ToolpathPalette
{
    public static readonly SKColor BedFillColor = new(0xF4, 0xF5, 0xF7);
    public static readonly SKColor TravelColor = new(0xB9, 0x1C, 0x1C, 0xD9);
    public static readonly SKColor OverscanColor = new(0x4B, 0x55, 0x63, 0xE6);
    public static readonly SKColor CutOverlayColor = new(0x0F, 0x76, 0x6E, 180);
    public static readonly SKColor DefaultCutColor = new(0x25, 0x63, 0xEB);

    public static SKPathEffect CreateTravelDashEffect() => SKPathEffect.CreateDash(new[] { 4f, 4f }, 0f);
}
