using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;

namespace BeamScribe.App.Workflows;

public sealed class ToolpathWorkflow : IToolpathWorkflow
{
    private readonly IWorkspaceSession _session;
    private readonly IToolpathGenerator _generator;
    private readonly IGCodeEmitter _emitter;
    private readonly IFileSystem _fileSystem;
    private readonly IFileDialogService _fileDialogs;
    private readonly IUserPromptService _prompts;
    private readonly IFeatureDialogService _featureDialogs;
    private readonly ToolpathOverlayCoordinator _overlayCoordinator;

    public bool IsGenerating { get; private set; }
    public Task? LastOverlayBuildTask => _overlayCoordinator.LastBuildTask;

    public event Action? StateChanged;
    public event Action<string>? LogMessage;

    public ToolpathWorkflow(
        IWorkspaceSession session,
        IToolpathGenerator generator,
        IGCodeEmitter emitter,
        IFileSystem fileSystem,
        IFileDialogService fileDialogs,
        IUserPromptService prompts,
        IFeatureDialogService featureDialogs,
        IUiDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(generator);
        ArgumentNullException.ThrowIfNull(emitter);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(fileDialogs);
        ArgumentNullException.ThrowIfNull(prompts);
        ArgumentNullException.ThrowIfNull(featureDialogs);
        ArgumentNullException.ThrowIfNull(dispatcher);

        _session = session;
        _generator = generator;
        _emitter = emitter;
        _fileSystem = fileSystem;
        _fileDialogs = fileDialogs;
        _prompts = prompts;
        _featureDialogs = featureDialogs;

        _overlayCoordinator = new ToolpathOverlayCoordinator(
            _generator.Generate,
            dispatcher.BeginInvoke,
            job => _session.Canvas?.SetToolpathOverlay(job, 0),
            (ex, reportLimitError) =>
            {
                LogMessage?.Invoke($"[WARN] Toolpath overlay skipped: {ex.Message}");
                if (reportLimitError)
                {
                    _prompts.ShowError(ex.Message, "Toolpath Limit Exceeded");
                }
            });
    }

    public void ScheduleOverlayRebuild(bool showOverlay, bool reportLimitError = false)
    {
        if (_session.Canvas is null) return;
        _session.Canvas.ShowToolpathOverlay = showOverlay;
        if (!showOverlay)
        {
            _overlayCoordinator.Clear();
            return;
        }

        _overlayCoordinator.ScheduleRebuild(_session.Document.Clone(), _session.ActiveMachine.Clone(), reportLimitError);
    }

    public Task ExportGCodeAsync() => RunGenerationAsync(
        skipEmitWhenEmpty: true,
        limitWarningPrefix: "Export G-Code blocked",
        async (job, gcode, _, _) =>
        {
            if (job.Moves.Count == 0)
            {
                _prompts.ShowInfo("Nothing to export (no enabled shapes or layers).", "Export G-Code");
                return;
            }

            string? path = _fileDialogs.SaveFile("G-Code Files (*.gcode;*.nc)|*.gcode;*.nc", ".gcode", "laser_job.gcode");
            if (path is null) return;

            try
            {
                await _fileSystem.WriteAllLinesAsync(path, gcode);
                LogMessage?.Invoke($"Exported {gcode.Count} G-code lines to {path}");
            }
            catch (Exception ex)
            {
                _prompts.ShowError($"Failed to export G-code:\n{ex.Message}", "Export G-Code Error");
            }
        });

    public Task PreviewToolpathAsync() => RunGenerationAsync(
        skipEmitWhenEmpty: false,
        limitWarningPrefix: "Toolpath preview blocked",
        (job, gcode, docSnapshot, machineSnapshot) =>
        {
            _featureDialogs.ShowGCodePreview(job, machineSnapshot, docSnapshot.Layers, gcode);
            return Task.CompletedTask;
        });

    private async Task RunGenerationAsync(
        bool skipEmitWhenEmpty,
        string limitWarningPrefix,
        Func<ToolpathJob, List<string>, LaserDocument, MachineProfile, Task> onCompleted)
    {
        if (IsGenerating) return;
        IsGenerating = true;
        StateChanged?.Invoke();
        try
        {
            var docSnapshot = _session.Document.Clone();
            var machineSnapshot = _session.ActiveMachine.Clone();
            var originMode = docSnapshot.OriginMode;
            var jobAnchor = docSnapshot.JobAnchor;

            (ToolpathJob Job, List<string> GCode) result;
            try
            {
                result = await Task.Run(() =>
                {
                    var job = _generator.Generate(docSnapshot, machineSnapshot, CancellationToken.None);
                    var gcode = !skipEmitWhenEmpty || job.Moves.Count > 0
                        ? _emitter.Emit(job, machineSnapshot, originMode, jobAnchor)
                        : new List<string>();
                    return (job, gcode);
                });
            }
            catch (ToolpathLimitExceededException ex)
            {
                LogMessage?.Invoke($"[WARN] {limitWarningPrefix}: {ex.Message}");
                _prompts.ShowError(ex.Message, "Toolpath Limit Exceeded");
                return;
            }

            await onCompleted(result.Job, result.GCode, docSnapshot, machineSnapshot);
        }
        finally
        {
            IsGenerating = false;
            StateChanged?.Invoke();
        }
    }

    public void Dispose() => _overlayCoordinator.Dispose();
}
