namespace BeamScribe.Core.Models;

public enum OriginMode
{
    AbsoluteCoords,
    CurrentPosition,
    UserOrigin
}

public enum LaserCommandMode
{
    M4Dynamic,
    M3Constant
}

public enum GrblStreamingMode
{
    Synchronous,
    Buffered
}

public sealed class MachineProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Vevor 400x400 GRBL";
    public double WorkAreaWidthMm { get; set; } = 400.0;
    public double WorkAreaHeightMm { get; set; } = 400.0;
    public int BaudRate { get; set; } = 115200;
    public int MaxSValue { get; set; } = 1000;
    public LaserCommandMode LaserCommandMode { get; set; } = LaserCommandMode.M4Dynamic;
    public bool HasHoming { get; set; } = true;
    public bool HomeBeforeStart { get; set; } = true;
    public OriginMode DefaultOriginMode { get; set; } = OriginMode.AbsoluteCoords;
    public bool ReturnToOriginOnFinish { get; set; } = true;
    public double FramePowerPercent { get; set; } = 1.5;
    public double FrameSpeedMmPerMin { get; set; } = 3000.0;
    public double FirePowerPercent { get; set; } = 1.5;
    public double CurveToleranceMm { get; set; } = 0.05;
    public double TravelSpeedEstimateMmPerMin { get; set; } = 4000.0;
    public bool AutoConnectOnStartup { get; set; } = true;
    public GrblStreamingMode StreamingMode { get; set; } = GrblStreamingMode.Synchronous;
    public int RxBufferSizeBytes { get; set; } = 64;
    public int StatusPollIntervalMs { get; set; } = 250;
    public bool PollStatusDuringJob { get; set; } = true;
    public bool DtrEnable { get; set; } = true;
    public bool RtsEnable { get; set; } = true;
    public bool UseCrLfLineEndings { get; set; }
    public int CommandAckTimeoutSeconds { get; set; } = 60;
    public bool UseCompactGCode { get; set; } = true;
    public string JobStartGCode { get; set; } = MachineProfileLimits.DefaultJobStartGCode;
    public string JobEndGCode { get; set; } = MachineProfileLimits.DefaultJobEndGCode;
    public bool EnableJobWebhooks { get; set; }
    public string JobWebhookUrl { get; set; } = string.Empty;
    public int JobWebhookTimeoutSeconds { get; set; } = MachineProfileLimits.DefaultWebhookTimeoutSeconds;
    public bool AbortJobOnStartWebhookFailure { get; set; } = true;

    public MachineProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        WorkAreaWidthMm = WorkAreaWidthMm,
        WorkAreaHeightMm = WorkAreaHeightMm,
        BaudRate = BaudRate,
        MaxSValue = MaxSValue,
        LaserCommandMode = LaserCommandMode,
        HasHoming = HasHoming,
        HomeBeforeStart = HomeBeforeStart,
        DefaultOriginMode = DefaultOriginMode,
        ReturnToOriginOnFinish = ReturnToOriginOnFinish,
        FramePowerPercent = FramePowerPercent,
        FrameSpeedMmPerMin = FrameSpeedMmPerMin,
        FirePowerPercent = FirePowerPercent,
        CurveToleranceMm = CurveToleranceMm,
        TravelSpeedEstimateMmPerMin = TravelSpeedEstimateMmPerMin,
        AutoConnectOnStartup = AutoConnectOnStartup,
        StreamingMode = StreamingMode,
        RxBufferSizeBytes = RxBufferSizeBytes,
        StatusPollIntervalMs = StatusPollIntervalMs,
        PollStatusDuringJob = PollStatusDuringJob,
        DtrEnable = DtrEnable,
        RtsEnable = RtsEnable,
        UseCrLfLineEndings = UseCrLfLineEndings,
        CommandAckTimeoutSeconds = CommandAckTimeoutSeconds,
        UseCompactGCode = UseCompactGCode,
        JobStartGCode = JobStartGCode,
        JobEndGCode = JobEndGCode,
        EnableJobWebhooks = EnableJobWebhooks,
        JobWebhookUrl = JobWebhookUrl,
        JobWebhookTimeoutSeconds = JobWebhookTimeoutSeconds,
        AbortJobOnStartWebhookFailure = AbortJobOnStartWebhookFailure
    };
}
