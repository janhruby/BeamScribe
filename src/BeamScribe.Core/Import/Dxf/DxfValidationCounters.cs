namespace BeamScribe.Core.Import;

internal sealed class DxfValidationCounters
{
    public int TextCount { get; set; }
    public int HatchCount { get; set; }
    public int ImageCount { get; set; }
    public int AnnotationCount { get; set; }
    public int BlockDepthExceededCount { get; set; }
    public int CyclicBlockCount { get; set; }
    public int ExpandedEntityCount { get; set; }
    public bool EntityLimitReached { get; set; }
    public int ExpandedVertexCount { get; set; }
    public bool VertexLimitReached { get; set; }
    public int SplineFallbackCount { get; set; }
    public int DegenerateCount { get; set; }
    public Dictionary<string, int> OtherUnsupportedCounts { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> MissingBlockCounts { get; } = new(StringComparer.OrdinalIgnoreCase);

    public double MinZMm { get; private set; } = double.PositiveInfinity;
    public double MaxZMm { get; private set; } = double.NegativeInfinity;
    public double ZSpanMm => HasZPoints ? MaxZMm - MinZMm : 0;
    public bool HasZVariation => HasZPoints && (MaxZMm - MinZMm) > 0.1;
    private bool HasZPoints => double.IsFinite(MinZMm) && double.IsFinite(MaxZMm);

    public void RecordZ(double zMm)
    {
        if (!double.IsFinite(zMm)) return;
        if (zMm < MinZMm) MinZMm = zMm;
        if (zMm > MaxZMm) MaxZMm = zMm;
    }

    public void RecordMissingBlock(string blockName) =>
        MissingBlockCounts[blockName] = MissingBlockCounts.TryGetValue(blockName, out int c) ? c + 1 : 1;

    public void RecordUnsupported(string? rawType)
    {
        string type = (rawType ?? "UNKNOWN").Trim().ToUpperInvariant();
        switch (type)
        {
            case "TEXT" or "MTEXT":
                TextCount++;
                break;
            case "HATCH":
                HatchCount++;
                break;
            case "IMAGE" or "WIPEOUT" or "OLEFRAME" or "OLE2FRAME" or "UNDERLAY" or "PDFUNDERLAY" or "DGNUNDERLAY" or "DWFUNDERLAY":
                ImageCount++;
                break;
            case "DIMENSION" or "LEADER" or "MLEADER" or "TOLERANCE" or "ATTDEF" or "ATTRIB":
                AnnotationCount++;
                break;
            default:
                OtherUnsupportedCounts[type] = OtherUnsupportedCounts.TryGetValue(type, out int c) ? c + 1 : 1;
                break;
        }
    }
}
