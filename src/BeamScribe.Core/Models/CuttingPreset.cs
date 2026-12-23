using System;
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

    public void ApplyTo(LaserLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);

        layer.Mode = Mode;
        layer.SpeedMmPerMin = double.IsFinite(SpeedMmPerMin) ? Math.Max(1.0, SpeedMmPerMin) : 600;
        layer.PowerPercent = double.IsFinite(PowerPercent) ? Math.Clamp(PowerPercent, 0, 100) : 80;
        layer.Passes = ToolpathLimits.ClampPasses(Passes);
        layer.HatchIntervalMm = ToolpathLimits.ClampHatchIntervalMm(HatchIntervalMm);
        layer.HatchAngleDeg = double.IsFinite(HatchAngleDeg) ? HatchAngleDeg : 0;
        layer.OverscanMm = ToolpathLimits.ClampOverscanMm(OverscanMm);
        layer.KerfOffsetMm = ToolpathLimits.ClampKerfOffsetMm(KerfOffsetMm);
        layer.DashLengthMm = ToolpathLimits.ClampDashLengthMm(DashLengthMm);
        layer.DashGapMm = ToolpathLimits.ClampDashGapMm(DashGapMm);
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
        DashGapMm = layer.DashGapMm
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
        DashGapMm = DashGapMm
    };
}
