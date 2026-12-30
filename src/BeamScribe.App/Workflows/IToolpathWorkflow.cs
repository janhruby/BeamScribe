using BeamScribe.Core.Toolpath;

namespace BeamScribe.App.Workflows;

public interface IToolpathWorkflow : IDisposable
{
    bool IsGenerating { get; }
    Task? LastOverlayBuildTask { get; }

    event Action? StateChanged;
    event Action<string>? LogMessage;

    void ScheduleOverlayRebuild(bool showOverlay, bool reportLimitError = false);
    Task ExportGCodeAsync();
    Task PreviewToolpathAsync();
}
