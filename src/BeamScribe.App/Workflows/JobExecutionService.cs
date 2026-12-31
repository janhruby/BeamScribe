using System.Globalization;
using BeamScribe.App.Services;
using BeamScribe.Core.Grbl;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;
using BeamScribe.Core.Webhooks;

namespace BeamScribe.App.Workflows;

public sealed class JobExecutionService : IJobExecutionService
{
    private sealed class ActiveJobContext
    {
        public volatile bool EmergencyStopRequested;
    }

    private readonly IWorkspaceSession _session;
    private readonly IGrblController _grbl;
    private readonly IToolpathGenerator _generator;
    private readonly IGCodeEmitter _emitter;
    private readonly IJobWebhookCoordinator _webhooks;
    private readonly IUserPromptService _prompts;

    private CancellationTokenSource? _jobRunCts;
    private ActiveJobContext? _activeJobContext;

    public bool IsJobRunning { get; private set; }
    public bool IsJobPaused { get; private set; }
    public string ProgressText { get; private set; } = "Ready";

    public event Action? StateChanged;
    public event Action<string>? LogMessage;
    public event Action? FlushRequested;
    public event Action? ResetJobIndicatorsRequested;

    public JobExecutionService(
        IWorkspaceSession session,
        IGrblController grbl,
        IToolpathGenerator generator,
        IGCodeEmitter emitter,
        IJobWebhookCoordinator webhooks,
        IUserPromptService prompts)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(grbl);
        ArgumentNullException.ThrowIfNull(generator);
        ArgumentNullException.ThrowIfNull(emitter);
        ArgumentNullException.ThrowIfNull(webhooks);
        ArgumentNullException.ThrowIfNull(prompts);

        _session = session;
        _grbl = grbl;
        _generator = generator;
        _emitter = emitter;
        _webhooks = webhooks;
        _prompts = prompts;
    }

    public Task RunFrameAsync(string? portName) => ExecuteMachineRunAsync(
        limitWarningPrefix: "Frame",
        resetJobState: false,
        executeWorkflow: async (docSnapshot, machineSnapshot, token) =>
        {
            var (job, frameGcode) = await Task.Run(() =>
            {
                var generated = _generator.Generate(docSnapshot, machineSnapshot, token);
                var gcode = generated.Bounds.IsEmpty
                    ? new List<string>()
                    : _emitter.GenerateFrameGCode(generated.Bounds, machineSnapshot, docSnapshot.OriginMode, docSnapshot.JobAnchor);
                return (generated, gcode);
            }, token);

            token.ThrowIfCancellationRequested();

            if (job.Bounds.IsEmpty)
            {
                SetProgress("Ready");
                _prompts.ShowInfo("No enabled shapes to frame.", "Frame");
                return;
            }

            if (!_prompts.ConfirmWarning(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Run frame trace ({0:0.0} × {1:0.0} mm) on \"{2}\" ({3}) at {4:0.#}% power?\n\nEnsure the work area is clear and safety eyewear is worn.",
                        job.Bounds.Width,
                        job.Bounds.Height,
                        machineSnapshot.Name,
                        portName ?? "connected port",
                        machineSnapshot.FramePowerPercent),
                    "Confirm Frame Bounds"))
            {
                SetProgress("Ready");
                return;
            }

            token.ThrowIfCancellationRequested();
            SetProgress("Framing...");
            await _grbl.RunFrameAsync(frameGcode, token);
            SetProgress("Frame complete");
        },
        onUnexpectedError: ex => LogMessage?.Invoke($"Frame error: {ex.Message}"));

    public Task StartJobAsync(string? portName, GrblUiFlushBatcher uiBatcher) => ExecuteMachineRunAsync(
        limitWarningPrefix: "Job",
        resetJobState: true,
        executeWorkflow: async (docSnapshot, machineSnapshot, token) =>
        {
            var job = await Task.Run(() => _generator.Generate(docSnapshot, machineSnapshot, token), token);
            token.ThrowIfCancellationRequested();

            if (job.Moves.Count == 0)
            {
                SetProgress("Ready");
                _prompts.ShowInfo("Nothing to cut/engrave.", "Start Job");
                return;
            }

            var summary = BuildPreBurnSummary(job, docSnapshot, machineSnapshot, portName);
            if (!_prompts.ShowPreBurnConfirmation(summary))
            {
                SetProgress("Ready");
                return;
            }

            token.ThrowIfCancellationRequested();
            SetProgress("Generating G-code...");
            var gcode = await Task.Run(
                () => _emitter.Emit(job, machineSnapshot, docSnapshot.OriginMode, docSnapshot.JobAnchor, token),
                token);
            token.ThrowIfCancellationRequested();

            await RunJobWithWebhooksAsync(job, gcode, docSnapshot, machineSnapshot, portName ?? "Unknown", uiBatcher, token);
        },
        onUnexpectedError: ex =>
        {
            FlushRequested?.Invoke();
            SetProgress("Error");
            _prompts.ShowError($"Job stopped with error: {ex.Message}", "GRBL Error");
        });

    public void PauseResumeJob()
    {
        if (IsJobPaused)
        {
            _grbl.ResumeJob();
            IsJobPaused = false;
        }
        else
        {
            _grbl.PauseJob();
            IsJobPaused = true;
        }
        StateChanged?.Invoke();
        FlushRequested?.Invoke();
    }

    public async Task EmergencyStopAsync()
    {
        if (_activeJobContext is { } activeJob)
        {
            activeJob.EmergencyStopRequested = true;
        }

        var jobRunCts = _jobRunCts;
        if (jobRunCts is not null)
        {
            try
            {
                await jobRunCts.CancelAsync();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        IsJobRunning = false;
        IsJobPaused = false;
        ProgressText = "E-STOP";
        StateChanged?.Invoke();
        await _grbl.EmergencyStopAsync();
        FlushRequested?.Invoke();
        ProgressText = "E-STOP";
        StateChanged?.Invoke();
    }

    private async Task RunJobWithWebhooksAsync(
        ToolpathJob job,
        List<string> gcode,
        LaserDocument docSnapshot,
        MachineProfile machineSnapshot,
        string portName,
        GrblUiFlushBatcher uiBatcher,
        CancellationToken token)
    {
        bool usesNativeAirAssist = job.LayerAirAssistModes.Values.Any(m => m != AirAssistMode.Off);
        TimeSpan webhookTimeout = TimeSpan.FromSeconds(
            MachineProfileLimits.ClampWebhookTimeoutSeconds(machineSnapshot.JobWebhookTimeoutSeconds));

        var jobContext = new ActiveJobContext();
        _activeJobContext = jobContext;
        bool startWebhookAttempted = machineSnapshot.EnableJobWebhooks && !string.IsNullOrWhiteSpace(machineSnapshot.JobWebhookUrl);
        bool jobExecutionStarted = false;

        try
        {
            if (startWebhookAttempted) SetProgress("Sending start webhook...");
            bool canProceed = await _webhooks.TrySendStartAsync(
                machineSnapshot,
                portName,
                docSnapshot.OriginMode,
                job,
                usesNativeAirAssist,
                webhookTimeout,
                msg => LogMessage?.Invoke(msg),
                () => FlushRequested?.Invoke(),
                msg =>
                {
                    SetProgress("Error");
                    _prompts.ShowError(msg, "Start Webhook Failed");
                },
                token);
            if (!canProceed) return;

            jobExecutionStarted = true;
            if (machineSnapshot.HasHoming && machineSnapshot.HomeBeforeStart)
            {
                SetProgress("Homing...");
                await _grbl.HomeAndWaitAsync(token);
            }

            await _grbl.StreamJobAsync(gcode, uiBatcher, token);
            SetProgress("Waiting for machine to finish...");
            await _grbl.WaitForIdleAsync(token);

            if (startWebhookAttempted) SetProgress("Sending end webhook...");
            await _webhooks.SendTerminalAsync(
                machineSnapshot,
                JobWebhookEvent.JobEnd,
                portName,
                docSnapshot.OriginMode,
                job,
                usesNativeAirAssist,
                webhookTimeout,
                reason: null,
                msg => LogMessage?.Invoke(msg));

            FlushRequested?.Invoke();
            SetProgress("Job complete");
        }
        catch (OperationCanceledException)
        {
            if (jobExecutionStarted || (startWebhookAttempted && jobContext.EmergencyStopRequested))
            {
                var terminalEvent = jobContext.EmergencyStopRequested ? JobWebhookEvent.JobEStop : JobWebhookEvent.JobError;
                string reason = jobContext.EmergencyStopRequested ? "Emergency stop triggered" : "Job cancelled";
                await _webhooks.SendTerminalAsync(machineSnapshot, terminalEvent, portName, docSnapshot.OriginMode, job, usesNativeAirAssist, webhookTimeout, reason, msg => LogMessage?.Invoke(msg));
            }
            throw;
        }
        catch (Exception ex)
        {
            if (jobExecutionStarted)
            {
                await _webhooks.SendTerminalAsync(machineSnapshot, JobWebhookEvent.JobError, portName, docSnapshot.OriginMode, job, usesNativeAirAssist, webhookTimeout, ex.Message, msg => LogMessage?.Invoke(msg));
            }
            throw;
        }
        finally
        {
            if (ReferenceEquals(_activeJobContext, jobContext))
            {
                _activeJobContext = null;
            }
        }
    }

    private async Task ExecuteMachineRunAsync(
        string limitWarningPrefix,
        bool resetJobState,
        Func<LaserDocument, MachineProfile, CancellationToken, Task> executeWorkflow,
        Action<Exception> onUnexpectedError)
    {
        if (IsJobRunning) return;
        var docSnapshot = _session.Document.Clone();
        var machineSnapshot = _session.ActiveMachine.Clone();
        _grbl.UpdateOptions(GrblConnectionOptions.FromProfile(machineSnapshot));

        var cts = new CancellationTokenSource();
        _jobRunCts = cts;
        var token = cts.Token;

        IsJobRunning = true;
        if (resetJobState)
        {
            IsJobPaused = false;
            ResetJobIndicatorsRequested?.Invoke();
        }
        SetProgress("Generating toolpath...");

        try
        {
            await executeWorkflow(docSnapshot, machineSnapshot, token);
        }
        catch (ToolpathLimitExceededException ex)
        {
            LogMessage?.Invoke($"[WARN] {limitWarningPrefix} blocked: {ex.Message}");
            FlushRequested?.Invoke();
            SetProgress("Ready");
            _prompts.ShowError(ex.Message, "Toolpath Limit Exceeded");
        }
        catch (OperationCanceledException)
        {
            FlushRequested?.Invoke();
            if (!string.Equals(ProgressText, "E-STOP", StringComparison.Ordinal))
            {
                SetProgress("Stopped");
            }
        }
        catch (Exception ex)
        {
            onUnexpectedError(ex);
        }
        finally
        {
            FlushRequested?.Invoke();
            IsJobRunning = false;
            if (resetJobState) IsJobPaused = false;
            if (ReferenceEquals(_jobRunCts, cts)) _jobRunCts = null;
            cts.Dispose();
            StateChanged?.Invoke();
        }
    }

    private void SetProgress(string text)
    {
        ProgressText = text;
        StateChanged?.Invoke();
    }

    private static PreBurnSummary BuildPreBurnSummary(ToolpathJob job, LaserDocument doc, MachineProfile machine, string? portName)
    {
        int peakPowerS = 0;
        foreach (var move in job.Moves)
        {
            if (move.PowerS > peakPowerS) peakPowerS = move.PowerS;
        }

        double peakPowerPercent = machine.MaxSValue > 0
            ? Math.Clamp(peakPowerS * 100.0 / machine.MaxSValue, 0.0, 100.0)
            : 0.0;

        string sanitizedStart = MachineProfileLimits.SanitizeCustomGCode(machine.JobStartGCode, string.Empty);
        string sanitizedEnd = MachineProfileLimits.SanitizeCustomGCode(machine.JobEndGCode, string.Empty);
        string? customStartGCode = MachineProfileLimits.IsNonDefaultJobStartGCode(sanitizedStart) ? sanitizedStart : null;
        string? customEndGCode = MachineProfileLimits.IsNonDefaultJobEndGCode(sanitizedEnd) ? sanitizedEnd : null;

        var warnings = job.Warnings.ToList();
        if (customStartGCode is not null || customEndGCode is not null)
        {
            warnings.Add("Custom Job Start/End G-code is active for this machine profile. Review the custom commands below before starting.");
        }

        return new PreBurnSummary(
            MachineProfileName: machine.Name,
            PortName: portName ?? "Unknown",
            OriginMode: doc.OriginMode,
            JobAnchor: doc.JobAnchor,
            JobBoundsMm: job.Bounds,
            PeakPowerPercent: peakPowerPercent,
            PeakPowerS: peakPowerS,
            MaxSValue: machine.MaxSValue,
            MoveCount: job.Moves.Count,
            EstimatedDuration: job.EstimatedDuration,
            WillHomeBeforeStart: machine.HasHoming && machine.HomeBeforeStart,
            Warnings: warnings,
            CustomJobStartGCode: customStartGCode,
            CustomJobEndGCode: customEndGCode);
    }

    public void Dispose()
    {
        _jobRunCts?.Cancel();
        _jobRunCts?.Dispose();
    }
}
