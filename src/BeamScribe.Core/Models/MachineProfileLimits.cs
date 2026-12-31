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

    public const string DefaultJobStartGCode = CustomGCodePolicy.DefaultJobStartGCode;
    public const string DefaultJobEndGCode = CustomGCodePolicy.DefaultJobEndGCode;
    public const int MaxCustomGCodeLength = CustomGCodePolicy.MaxCustomGCodeLength;

    public const int MinWebhookTimeoutSeconds = WebhookUrlValidator.MinWebhookTimeoutSeconds;
    public const int MaxWebhookTimeoutSeconds = WebhookUrlValidator.MaxWebhookTimeoutSeconds;
    public const int DefaultWebhookTimeoutSeconds = WebhookUrlValidator.DefaultWebhookTimeoutSeconds;
    public const int MaxWebhookUrlLength = WebhookUrlValidator.MaxWebhookUrlLength;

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
        WebhookUrlValidator.ClampWebhookTimeoutSeconds(value);

    public static string SanitizeWebhookUrl(string? value) =>
        WebhookUrlValidator.SanitizeWebhookUrl(value);

    public static bool TryValidateWebhookUrl(string? value, out string? errorMessage) =>
        WebhookUrlValidator.TryValidateWebhookUrl(value, out errorMessage);

    public static bool TryValidateCustomGCode(string? value, string fieldLabel, out string? errorMessage) =>
        CustomGCodePolicy.TryValidateCustomGCode(value, fieldLabel, out errorMessage);

    public static bool IsProhibitedCustomGCodeLine(string? line) =>
        CustomGCodePolicy.IsProhibitedCustomGCodeLine(line);

    public static bool TryGetProhibitedCustomGCodeReason(string? line, out string? reason) =>
        CustomGCodePolicy.TryGetProhibitedCustomGCodeReason(line, out reason);

    public static string StripGCodeComments(string line) =>
        CustomGCodePolicy.StripGCodeComments(line);

    public static bool IsNonDefaultJobStartGCode(string? value) =>
        CustomGCodePolicy.IsNonDefaultJobStartGCode(value);

    public static bool IsNonDefaultJobEndGCode(string? value) =>
        CustomGCodePolicy.IsNonDefaultJobEndGCode(value);

    public static bool HasNonDefaultCustomGCode(MachineProfile profile) =>
        CustomGCodePolicy.HasNonDefaultCustomGCode(profile);

    public static string SanitizeCustomGCode(string? value, string defaultValue) =>
        CustomGCodePolicy.SanitizeCustomGCode(value, defaultValue);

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
        profile.JobStartGCode = CustomGCodePolicy.SanitizeCustomGCode(profile.JobStartGCode, DefaultJobStartGCode);
        profile.JobEndGCode = CustomGCodePolicy.SanitizeCustomGCode(profile.JobEndGCode, DefaultJobEndGCode);
        profile.JobWebhookUrl = WebhookUrlValidator.SanitizeWebhookUrl(profile.JobWebhookUrl);
        profile.JobWebhookTimeoutSeconds = WebhookUrlValidator.ClampWebhookTimeoutSeconds(profile.JobWebhookTimeoutSeconds);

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

    public static CuttingPreset Sanitize(CuttingPreset preset) =>
        CuttingPresetSanitizer.Sanitize(preset);

    public static List<CuttingPreset> SanitizeList(IEnumerable<CuttingPreset?>? presets) =>
        CuttingPresetSanitizer.SanitizeList(presets);
}
