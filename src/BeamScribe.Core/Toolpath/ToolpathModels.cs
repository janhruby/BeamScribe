using BeamScribe.Core.Geometry;

namespace BeamScribe.Core.Toolpath;

public sealed record ToolpathMove(
    Point2D Start,
    Point2D End,
    bool IsTravel,
    bool IsOverscan,
    double FeedRate,
    int PowerS,
    Guid LayerId)
{
    public double Length => Start.DistanceTo(End);
}

public sealed class ToolpathJob
{
    public List<ToolpathMove> Moves { get; } = new();
    public Dictionary<Guid, BeamScribe.Core.Models.AirAssistMode> LayerAirAssistModes { get; } = new();
    public Rect2D Bounds { get; set; } = Rect2D.Empty;
    public double TotalCutDistanceMm { get; set; }
    public double TotalTravelDistanceMm { get; set; }
    public TimeSpan EstimatedDuration { get; set; }
    public List<string> Warnings { get; } = new();
}
