using BeamScribe.Core.Grbl;

namespace BeamScribe.App.Workflows;

public interface IJobExecutionService : IDisposable
{
    bool IsJobRunning { get; }
    bool IsJobPaused { get; }
    string ProgressText { get; }

    event Action? StateChanged;
    event Action<string>? LogMessage;
    event Action? FlushRequested;
    event Action? ResetJobIndicatorsRequested;

    Task RunFrameAsync(string? portName);
    Task StartJobAsync(string? portName, GrblUiFlushBatcher uiBatcher);
    void PauseResumeJob();
    Task EmergencyStopAsync();
}
