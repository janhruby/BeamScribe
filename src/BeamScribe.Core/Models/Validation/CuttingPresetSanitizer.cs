using BeamScribe.Core.Toolpath;

namespace BeamScribe.Core.Models;

public static class CuttingPresetSanitizer
{
    public static CuttingPreset Sanitize(CuttingPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);

        if (preset.Id == Guid.Empty)
        {
            preset.Id = Guid.NewGuid();
        }

        preset.Name = string.IsNullOrWhiteSpace(preset.Name)
            ? "New Preset"
            : preset.Name.Trim();
        preset.Material ??= string.Empty;
        preset.Notes ??= string.Empty;
        preset.Mode = Enum.IsDefined(preset.Mode)
            ? preset.Mode
            : LaserOperationMode.Line;
        preset.AirAssistMode = Enum.IsDefined(preset.AirAssistMode)
            ? preset.AirAssistMode
            : AirAssistMode.Off;

        preset.ThicknessMm = ToolpathLimits.ClampThicknessMm(preset.ThicknessMm);
        preset.SpeedMmPerMin = ToolpathLimits.ClampSpeedMmPerMin(preset.SpeedMmPerMin);
        preset.PowerPercent = ToolpathLimits.ClampPowerPercent(preset.PowerPercent);
        preset.Passes = ToolpathLimits.ClampPasses(preset.Passes);
        preset.HatchIntervalMm = ToolpathLimits.ClampHatchIntervalMm(preset.HatchIntervalMm);
        preset.HatchAngleDeg = ToolpathLimits.ClampHatchAngleDeg(preset.HatchAngleDeg);
        preset.OverscanMm = ToolpathLimits.ClampOverscanMm(preset.OverscanMm);
        preset.KerfOffsetMm = ToolpathLimits.ClampKerfOffsetMm(preset.KerfOffsetMm);
        preset.DashLengthMm = ToolpathLimits.ClampDashLengthMm(preset.DashLengthMm);
        preset.DashGapMm = ToolpathLimits.ClampDashGapMm(preset.DashGapMm);

        return preset;
    }

    public static List<CuttingPreset> SanitizeList(IEnumerable<CuttingPreset?>? presets)
    {
        var result = new List<CuttingPreset>();
        if (presets is null)
        {
            return result;
        }

        foreach (var preset in presets)
        {
            if (preset is null)
            {
                continue;
            }

            result.Add(Sanitize(preset));
        }

        return result;
    }
}
