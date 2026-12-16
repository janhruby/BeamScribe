using System;

namespace BeamScribe.Core.Grbl;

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
    int SpindleS);

public enum LogDirection
{
    Tx,
    Rx,
    System
}

public sealed record GrblLogEntry(DateTime Timestamp, LogDirection Direction, string Text);

public sealed record JobProgress(int CompletedLines, int TotalLines, double Percent);
