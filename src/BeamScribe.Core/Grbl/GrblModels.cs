using BeamScribe.Core.Models;

namespace BeamScribe.Core.Grbl;

public sealed record GrblConnectionOptions(
    GrblStreamingMode StreamingMode = GrblStreamingMode.Synchronous,
    int RxBufferSizeBytes = 64,
    int StatusPollIntervalMs = 250,
    bool PollStatusDuringJob = true,
    bool DtrEnable = true,
    bool RtsEnable = true,
    bool UseCrLfLineEndings = false,
    int CommandAckTimeoutSeconds = 60)
{
    public static GrblConnectionOptions FromProfile(MachineProfile profile) => new(
        StreamingMode: profile.StreamingMode,
        RxBufferSizeBytes: Math.Clamp(profile.RxBufferSizeBytes, 32, GrblController.MaxRxBufferBytes),
        StatusPollIntervalMs: profile.StatusPollIntervalMs <= 0 ? 0 : Math.Clamp(profile.StatusPollIntervalMs, 100, 5000),
        PollStatusDuringJob: profile.PollStatusDuringJob,
        DtrEnable: profile.DtrEnable,
        RtsEnable: profile.RtsEnable,
        UseCrLfLineEndings: profile.UseCrLfLineEndings,
        CommandAckTimeoutSeconds: profile.CommandAckTimeoutSeconds <= 0 ? 0 : Math.Clamp(profile.CommandAckTimeoutSeconds, 5, 600));
}

public enum GrblState
{
    Disconnected,
    Idle,
    Run,
    Hold,
    Jog,
    Alarm,
    Door,
    Check,
    Home,
    Sleep,
    Unknown
}

public readonly record struct Position3D(double X, double Y, double Z);

public sealed record GrblStatus(
    GrblState State,
    Position3D MachinePos,
    Position3D WorkPos,
    Position3D Wco,
    double FeedRate,
    int SpindleS,
    bool MistCoolantActive = false,
    bool FloodCoolantActive = false);

public enum LogDirection
{
    Tx,
    Rx,
    System
}

public sealed record GrblLogEntry(DateTime Timestamp, LogDirection Direction, string Text);

public sealed record JobProgress(int CompletedLines, int TotalLines, double Percent);
