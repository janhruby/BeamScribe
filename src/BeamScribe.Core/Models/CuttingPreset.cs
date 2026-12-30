using BeamScribe.Core.Toolpath;

namespace BeamScribe.Core.Models;

public sealed class CuttingPreset
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "New Preset";
    public string Material { get; set; } = "Wood";
    public double ThicknessMm { get; set; } = 3.0;
    public string Notes { get; set; } = string.Empty;

    public LaserOperationMode Mode { get; set; } = LaserOperationMode.Line;
    public double SpeedMmPerMin { get; set; } = 600;
    public double PowerPercent { get; set; } = 80;
    public int Passes { get; set; } = 1;

    public double HatchIntervalMm { get; set; } = 0.12;
    public double HatchAngleDeg { get; set; } = 0;
    public double OverscanMm { get; set; } = 2.5;
    public double KerfOffsetMm { get; set; } = 0.0;
    public double DashLengthMm { get; set; } = 3.0;
    public double DashGapMm { get; set; } = 2.0;
    public AirAssistMode AirAssistMode { get; set; } = AirAssistMode.Off;

    public void ApplyTo(LaserLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);

        layer.Mode = Enum.IsDefined(Mode) ? Mode : LaserOperationMode.Line;
        layer.SpeedMmPerMin = ToolpathLimits.ClampSpeedMmPerMin(SpeedMmPerMin);
        layer.PowerPercent = ToolpathLimits.ClampPowerPercent(PowerPercent);
        layer.Passes = ToolpathLimits.ClampPasses(Passes);
        layer.HatchIntervalMm = ToolpathLimits.ClampHatchIntervalMm(HatchIntervalMm);
        layer.HatchAngleDeg = ToolpathLimits.ClampHatchAngleDeg(HatchAngleDeg);
        layer.OverscanMm = ToolpathLimits.ClampOverscanMm(OverscanMm);
        layer.KerfOffsetMm = ToolpathLimits.ClampKerfOffsetMm(KerfOffsetMm);
        layer.DashLengthMm = ToolpathLimits.ClampDashLengthMm(DashLengthMm);
        layer.DashGapMm = ToolpathLimits.ClampDashGapMm(DashGapMm);
        layer.AirAssistMode = Enum.IsDefined(AirAssistMode) ? AirAssistMode : AirAssistMode.Off;
    }

    public static CuttingPreset FromLayer(LaserLayer layer, string name, string material, double thicknessMm, string notes = "") => new()
    {
        Name = name,
        Material = material,
        ThicknessMm = thicknessMm,
        Notes = notes,
        Mode = layer.Mode,
        SpeedMmPerMin = layer.SpeedMmPerMin,
        PowerPercent = layer.PowerPercent,
        Passes = layer.Passes,
        HatchIntervalMm = layer.HatchIntervalMm,
        HatchAngleDeg = layer.HatchAngleDeg,
        OverscanMm = layer.OverscanMm,
        KerfOffsetMm = layer.KerfOffsetMm,
        DashLengthMm = layer.DashLengthMm,
        DashGapMm = layer.DashGapMm,
        AirAssistMode = Enum.IsDefined(layer.AirAssistMode) ? layer.AirAssistMode : AirAssistMode.Off
    };

    public CuttingPreset Clone() => new()
    {
        Id = Id,
        Name = Name,
        Material = Material,
        ThicknessMm = ThicknessMm,
        Notes = Notes,
        Mode = Mode,
        SpeedMmPerMin = SpeedMmPerMin,
        PowerPercent = PowerPercent,
        Passes = Passes,
        HatchIntervalMm = HatchIntervalMm,
        HatchAngleDeg = HatchAngleDeg,
        OverscanMm = OverscanMm,
        KerfOffsetMm = KerfOffsetMm,
        DashLengthMm = DashLengthMm,
        DashGapMm = DashGapMm,
        AirAssistMode = AirAssistMode
    };
}
