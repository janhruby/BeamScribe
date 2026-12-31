namespace BeamScribe.Core.Import;

internal enum SvgUnitMode
{
    Physical,
    Percent,
    PixelOrUnitless
}

internal sealed record SvgViewportInfo(
    double VbX,
    double VbY,
    double VbW,
    double VbH,
    double WidthMm,
    double HeightMm,
    bool HasViewBox,
    SvgUnitMode UnitMode,
    string DetectedUnitsLabel);

internal sealed class SvgValidationCounters
{
    public int LiveTextCount { get; set; }
    public int RasterImageCount { get; set; }
    public int ClipMaskFilterCount { get; set; }
    public int InvalidPathCount { get; set; }
    public int BrokenUseCount { get; set; }
    public int CyclicUseCount { get; set; }
    public int ForeignObjectCount { get; set; }
    public int TextLimitExceededCount { get; set; }
    public int VertexLimitExceededCount { get; set; }
    public int DegenerateCount { get; set; }
    public int TraversedElementCount { get; set; }
    public bool ElementLimitExceeded { get; set; }
    public bool HasCssStyleBlock { get; set; }
    public bool HasClassAttribute { get; set; }
}

internal sealed class SvgStyleState
{
    public string? Stroke { get; init; }
    public string? Fill { get; init; }
    public bool IsVisible { get; init; } = true;
}
