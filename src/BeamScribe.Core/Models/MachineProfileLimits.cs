using System.Globalization;
using System.Text;
using BeamScribe.Core.Toolpath;

namespace BeamScribe.Core.Models;

public static class MachineProfileLimits
{
    public const string DefaultProfileName = "Unnamed Machine";

    public const double MinWorkAreaMm = 10.0;
    public const double MaxWorkAreaMm = 10_000.0;
    public const double DefaultWorkAreaMm = 400.0;

    public const int MinBaudRate = 1_200;
    public const int MaxBaudRate = 1_000_000;
    public const int DefaultBaudRate = 115_200;

    public const int MinMaxSValue = 1;
    public const int MaxMaxSValue = 10_000;

    public const double MinSafetyPowerPercent = 0.1;
    public const double MaxSafetyPowerPercent = 20.0;
    public const double DefaultSafetyPowerPercent = 1.5;

    public const double MinFrameSpeedMmPerMin = 100.0;
    public const double MaxFrameSpeedMmPerMin = 60_000.0;
    public const double DefaultFrameSpeedMmPerMin = 3_000.0;

    public const double MinTravelSpeedMmPerMin = 100.0;
    public const double MaxTravelSpeedMmPerMin = 60_000.0;
    public const double DefaultTravelSpeedMmPerMin = 4_000.0;

    public const double MinCurveToleranceMm = 0.005;
    public const double MaxCurveToleranceMm = 10.0;
    public const double DefaultCurveToleranceMm = 0.05;

    public const int MinRxBufferSizeBytes = 32;
    public const int MaxRxBufferSizeBytes = 127;

    public const int MinStatusPollIntervalMs = 100;
    public const int MaxStatusPollIntervalMs = 5_000;

    public const int MinCommandAckTimeoutSeconds = 5;
    public const int MaxCommandAckTimeoutSeconds = 600;

    public const string DefaultJobStartGCode = "G21\nM5";
    public const string DefaultJobEndGCode = "M2";
    public const int MaxCustomGCodeLength = 4_000;

    public const int MinWebhookTimeoutSeconds = 1;
    public const int MaxWebhookTimeoutSeconds = 30;
    public const int DefaultWebhookTimeoutSeconds = 5;
    public const int MaxWebhookUrlLength = 2_048;

    public static double ClampWorkAreaMm(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinWorkAreaMm, MaxWorkAreaMm) : DefaultWorkAreaMm;

    public static int ClampBaudRate(int value) =>
        value <= 0 ? DefaultBaudRate : Math.Clamp(value, MinBaudRate, MaxBaudRate);

    public static int ClampMaxSValue(int value) =>
        Math.Clamp(value, MinMaxSValue, MaxMaxSValue);

    public static double ClampFramePowerPercent(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinSafetyPowerPercent, MaxSafetyPowerPercent) : DefaultSafetyPowerPercent;

    public static double ClampFirePowerPercent(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinSafetyPowerPercent, MaxSafetyPowerPercent) : DefaultSafetyPowerPercent;

    public static double ClampFrameSpeedMmPerMin(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinFrameSpeedMmPerMin, MaxFrameSpeedMmPerMin) : DefaultFrameSpeedMmPerMin;

    public static double ClampTravelSpeedMmPerMin(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinTravelSpeedMmPerMin, MaxTravelSpeedMmPerMin) : DefaultTravelSpeedMmPerMin;

    public static double ClampCurveToleranceMm(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, MinCurveToleranceMm, MaxCurveToleranceMm) : DefaultCurveToleranceMm;

    public static int ClampRxBufferSizeBytes(int value) =>
        Math.Clamp(value, MinRxBufferSizeBytes, MaxRxBufferSizeBytes);

    public static int ClampStatusPollIntervalMs(int value) =>
        value <= 0 ? 0 : Math.Clamp(value, MinStatusPollIntervalMs, MaxStatusPollIntervalMs);

    public static int ClampCommandAckTimeoutSeconds(int value) =>
        value <= 0 ? 0 : Math.Clamp(value, MinCommandAckTimeoutSeconds, MaxCommandAckTimeoutSeconds);

    public static int ClampWebhookTimeoutSeconds(int value) =>
        value <= 0 ? DefaultWebhookTimeoutSeconds : Math.Clamp(value, MinWebhookTimeoutSeconds, MaxWebhookTimeoutSeconds);

    public static string SanitizeWebhookUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var sb = new System.Text.StringBuilder(Math.Min(value.Length, MaxWebhookUrlLength));
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (!char.IsControl(c))
            {
                sb.Append(c);
            }

            if (sb.Length >= MaxWebhookUrlLength)
            {
                break;
            }
        }

        return sb.ToString().Trim();
    }

    public static bool TryValidateWebhookUrl(string? value, out string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errorMessage = null;
            return true;
        }

        string trimmed = value.Trim();
        if (trimmed.Length > MaxWebhookUrlLength)
        {
            errorMessage = $"Webhook URL must be at most {MaxWebhookUrlLength} characters.";
            return false;
        }

        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (char.IsControl(c) || char.IsWhiteSpace(c))
            {
                errorMessage = "Webhook URL cannot contain whitespace or control characters.";
                return false;
            }
        }

        string sample = trimmed.Replace("{event}", "job_start", StringComparison.OrdinalIgnoreCase);
        if (!Uri.TryCreate(sample, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            errorMessage = "Webhook URL must be an absolute http:// or https:// URL.";
            return false;
        }

        errorMessage = null;
        return true;
    }

    public static bool TryValidateCustomGCode(string? value, string fieldLabel, out string? errorMessage)
    {
        if (string.IsNullOrEmpty(value))
        {
            errorMessage = null;
            return true;
        }

        if (value.Contains('\0'))
        {
            errorMessage = $"{fieldLabel} cannot contain null characters.";
            return false;
        }

        if (value.Length > MaxCustomGCodeLength)
        {
            errorMessage = $"{fieldLabel} must be at most {MaxCustomGCodeLength} characters.";
            return false;
        }

        using var reader = new StringReader(value);
        int lineNumber = 0;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            if (TryGetProhibitedCustomGCodeReason(line, out string? reason))
            {
                errorMessage = $"{fieldLabel} line {lineNumber}: {reason}";
                return false;
            }
        }

        errorMessage = null;
        return true;
    }

    public static bool IsProhibitedCustomGCodeLine(string? line) =>
        TryGetProhibitedCustomGCodeReason(line, out _);

    public static bool TryGetProhibitedCustomGCodeReason(string? line, out string? reason)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            reason = null;
            return false;
        }

        string stripped = StripGCodeComments(line);
        if (string.IsNullOrWhiteSpace(stripped))
        {
            reason = null;
            return false;
        }

        if (stripped.Contains('$'))
        {
            reason = "GRBL system/settings commands starting with '$' are not allowed in custom G-code.";
            return true;
        }

        var compactBuilder = new StringBuilder(stripped.Length);
        for (int i = 0; i < stripped.Length; i++)
        {
            char c = stripped[i];
            if (!char.IsWhiteSpace(c))
            {
                compactBuilder.Append(char.ToUpperInvariant(c));
            }
        }

        string compact = compactBuilder.ToString();
        int idx = 0;
        while (idx < compact.Length)
        {
            char wordLetter = compact[idx];
            if (wordLetter < 'A' || wordLetter > 'Z')
            {
                idx++;
                continue;
            }

            idx++;
            int numStart = idx;
            if (idx < compact.Length && (compact[idx] == '+' || compact[idx] == '-'))
            {
                idx++;
            }

            bool hasDot = false;
            bool hasDigit = false;
            while (idx < compact.Length)
            {
                char ch = compact[idx];
                if (ch >= '0' && ch <= '9')
                {
                    hasDigit = true;
                    idx++;
                }
                else if (ch == '.' && !hasDot)
                {
                    hasDot = true;
                    idx++;
                }
                else
                {
                    break;
                }
            }

            if (!hasDigit)
            {
                continue;
            }

            if (!double.TryParse(
                    compact.AsSpan(numStart, idx - numStart),
                    NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,
                    out double wordValue))
            {
                continue;
            }

            if (wordLetter == 'G' && Math.Abs(wordValue - 20.0) < 1e-6)
            {
                reason = "Inch-mode override (G20) is not allowed in custom G-code; BeamScribe emits millimeters (G21).";
                return true;
            }

            if (wordLetter == 'M' && (Math.Abs(wordValue - 3.0) < 1e-6 || Math.Abs(wordValue - 4.0) < 1e-6))
            {
                reason = "Laser/spindle firing commands (M3/M4) are not allowed in custom G-code.";
                return true;
            }

            if (wordLetter == 'S' && Math.Abs(wordValue) > 1e-9)
            {
                reason = "Nonzero laser/spindle power (S) words are not allowed in custom G-code.";
                return true;
            }
        }

        reason = null;
        return false;
    }

    public static string StripGCodeComments(string line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(line.Length);
        int parenDepth = 0;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (parenDepth > 0)
            {
                if (c == ')')
                {
                    parenDepth--;
                }
                else if (c == '(')
                {
                    parenDepth++;
                }
                continue;
            }

            if (c == ';')
            {
                break;
            }

            if (c == '(')
            {
                parenDepth++;
                continue;
            }

            sb.Append(c);
        }

        return sb.ToString().Trim();
    }

    public static bool IsNonDefaultJobStartGCode(string? value) =>
        IsNonDefaultCustomGCode(value, DefaultJobStartGCode);

    public static bool IsNonDefaultJobEndGCode(string? value) =>
        IsNonDefaultCustomGCode(value, DefaultJobEndGCode);

    public static bool HasNonDefaultCustomGCode(MachineProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return IsNonDefaultJobStartGCode(profile.JobStartGCode) || IsNonDefaultJobEndGCode(profile.JobEndGCode);
    }

    private static bool IsNonDefaultCustomGCode(string? value, string defaultValue)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        string normalizedValue = NormalizeForComparison(value);
        if (string.IsNullOrEmpty(normalizedValue))
        {
            return false;
        }

        return !string.Equals(normalizedValue, NormalizeForComparison(defaultValue), StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeForComparison(string value)
    {
        var lines = new List<string>();
        using var reader = new StringReader(value);
        while (reader.ReadLine() is { } line)
        {
            string trimmed = line.Trim();
            if (!string.IsNullOrEmpty(trimmed))
            {
                lines.Add(trimmed);
            }
        }

        return string.Join('\n', lines);
    }

    public static string SanitizeCustomGCode(string? value, string defaultValue)
    {
        if (value is null)
        {
            return defaultValue;
        }

        var sb = new StringBuilder(Math.Min(value.Length, MaxCustomGCodeLength));
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\r')
            {
                if (i + 1 < value.Length && value[i + 1] == '\n')
                {
                    i++;
                }
                sb.Append('\n');
            }
            else if (c == '\n' || c == '\t' || !char.IsControl(c))
            {
                sb.Append(c);
            }

            if (sb.Length >= MaxCustomGCodeLength)
            {
                break;
            }
        }

        string normalized = sb.ToString();
        if (normalized.Length == 0)
        {
            return string.Empty;
        }

        string[] rawLines = normalized.Split('\n');
        var safeLines = new List<string>(rawLines.Length);
        for (int i = 0; i < rawLines.Length; i++)
        {
            if (!IsProhibitedCustomGCodeLine(rawLines[i]))
            {
                safeLines.Add(rawLines[i]);
            }
        }

        return string.Join('\n', safeLines);
    }

    public static MachineProfile Sanitize(MachineProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        if (profile.Id == Guid.Empty)
        {
            profile.Id = Guid.NewGuid();
        }

        profile.Name = string.IsNullOrWhiteSpace(profile.Name)
            ? DefaultProfileName
            : profile.Name.Trim();

        profile.WorkAreaWidthMm = ClampWorkAreaMm(profile.WorkAreaWidthMm);
        profile.WorkAreaHeightMm = ClampWorkAreaMm(profile.WorkAreaHeightMm);
        profile.BaudRate = ClampBaudRate(profile.BaudRate);
        profile.MaxSValue = ClampMaxSValue(profile.MaxSValue);
        profile.LaserCommandMode = Enum.IsDefined(profile.LaserCommandMode)
            ? profile.LaserCommandMode
            : LaserCommandMode.M4Dynamic;
        profile.DefaultOriginMode = Enum.IsDefined(profile.DefaultOriginMode)
            ? profile.DefaultOriginMode
            : OriginMode.AbsoluteCoords;
        profile.FramePowerPercent = ClampFramePowerPercent(profile.FramePowerPercent);
        profile.FrameSpeedMmPerMin = ClampFrameSpeedMmPerMin(profile.FrameSpeedMmPerMin);
        profile.FirePowerPercent = ClampFirePowerPercent(profile.FirePowerPercent);
        profile.CurveToleranceMm = ClampCurveToleranceMm(profile.CurveToleranceMm);
        profile.TravelSpeedEstimateMmPerMin = ClampTravelSpeedMmPerMin(profile.TravelSpeedEstimateMmPerMin);
        profile.StreamingMode = Enum.IsDefined(profile.StreamingMode)
            ? profile.StreamingMode
            : GrblStreamingMode.Synchronous;
        profile.RxBufferSizeBytes = ClampRxBufferSizeBytes(profile.RxBufferSizeBytes);
        profile.StatusPollIntervalMs = ClampStatusPollIntervalMs(profile.StatusPollIntervalMs);
        profile.CommandAckTimeoutSeconds = ClampCommandAckTimeoutSeconds(profile.CommandAckTimeoutSeconds);
        profile.JobStartGCode = SanitizeCustomGCode(profile.JobStartGCode, DefaultJobStartGCode);
        profile.JobEndGCode = SanitizeCustomGCode(profile.JobEndGCode, DefaultJobEndGCode);
        profile.JobWebhookUrl = SanitizeWebhookUrl(profile.JobWebhookUrl);
        profile.JobWebhookTimeoutSeconds = ClampWebhookTimeoutSeconds(profile.JobWebhookTimeoutSeconds);

        return profile;
    }

    public static List<MachineProfile> SanitizeList(IEnumerable<MachineProfile?>? profiles)
    {
        var result = new List<MachineProfile>();
        if (profiles is null)
        {
            return result;
        }

        foreach (var profile in profiles)
        {
            if (profile is null)
            {
                continue;
            }

            result.Add(Sanitize(profile));
        }

        return result;
    }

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
        preset.Material = preset.Material ?? string.Empty;
        preset.Notes = preset.Notes ?? string.Empty;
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
