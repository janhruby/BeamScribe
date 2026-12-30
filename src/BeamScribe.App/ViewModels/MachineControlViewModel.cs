using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using BeamScribe.App.Services;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Grbl;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;
using BeamScribe.Core.Webhooks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeamScribe.App.ViewModels;

public sealed partial class MachineControlViewModel : ObservableObject, IDisposable
{
    private const int MaxConsoleLines = 500;

    private sealed class ActiveJobContext
    {
        public volatile bool EmergencyStopRequested;
    }

    private readonly GrblController _grbl;
    private readonly Func<LaserDocument, MachineProfile, CancellationToken, ToolpathJob> _generateToolpath;
    private readonly Func<LaserDocument> _getDocument;
    private readonly Func<MachineProfile> _getMachine;
    private readonly AppSettings _settings;
    private readonly JsonStore _store;
    private readonly IDialogService _dialogs;
    private readonly IJobWebhookClient _webhookClient;
    private readonly List<string> _consoleHistory = new();
    private readonly BatchObservableCollection<string> _consoleLines = new();
    private readonly GrblUiFlushBatcher _uiBatcher;

    private CancellationTokenSource? _jobRunCts;
    private ActiveJobContext? _activeJobContext;
    private int _consoleHistoryIdx = -1;
    private bool _initialPortSelectionApplied;
    private bool _hasLastLaserHeadState;
    private Point2D? _lastLaserHeadPos;
    private bool _lastLaserIsFiring;

    public ObservableCollection<string> AvailablePorts { get; } = new();
    public ObservableCollection<string> ConsoleLines => _consoleLines;

    [ObservableProperty] public partial string? SelectedPort { get; set; }
    [ObservableProperty] public partial bool IsConnected { get; set; }
    [ObservableProperty] public partial bool IsJobRunning { get; set; }
    [ObservableProperty] public partial bool IsJobPaused { get; set; }
    [ObservableProperty] public partial bool IsLaserFiring { get; set; }
    [ObservableProperty] public partial bool IsMistCoolantActive { get; set; }
    [ObservableProperty] public partial bool IsFloodCoolantActive { get; set; }
    [ObservableProperty] public partial double JogStepMm { get; set; }
    [ObservableProperty] public partial double JogSpeedMmPerMin { get; set; }
    [ObservableProperty] public partial double JobProgressPercent { get; set; }
    [ObservableProperty] public partial string JobProgressText { get; set; }
    [ObservableProperty] public partial string GrblStateText { get; set; }
    [ObservableProperty] public partial Brush GrblStateBrush { get; set; }
    [ObservableProperty] public partial string MachinePosText { get; set; }
    [ObservableProperty] public partial string WorkPosText { get; set; }
    [ObservableProperty] public partial string ConsoleInput { get; set; }

    public double[] JogStepPresets { get; } = { 0.1, 1.0, 5.0, 10.0, 50.0 };

    public event Action<Point2D?, bool>? LaserHeadMoved;

    public MachineControlViewModel(
        Func<LaserDocument> getDocument,
        Func<MachineProfile> getMachine,
        AppSettings settings,
        JsonStore store,
        IDialogService dialogs)
        : this(getDocument, getMachine, settings, store, dialogs, generateToolpath: null, grbl: null, webhookClient: null)
    {
    }

    internal MachineControlViewModel(
        Func<LaserDocument> getDocument,
        Func<MachineProfile> getMachine,
        AppSettings settings,
        JsonStore store,
        IDialogService dialogs,
        Func<LaserDocument, MachineProfile, CancellationToken, ToolpathJob>? generateToolpath,
        GrblController? grbl = null,
        IJobWebhookClient? webhookClient = null)
    {
        _grbl = grbl ?? new GrblController();
        _getDocument = getDocument;
        _getMachine = getMachine;
        _settings = settings;
        _store = store;
        _dialogs = dialogs;
        _webhookClient = webhookClient ?? new HttpJobWebhookClient();
        var defaultGenerator = new ToolpathGenerator();
        _generateToolpath = generateToolpath ?? defaultGenerator.Generate;

        JogStepMm = settings.JogStepMm;
        JogSpeedMmPerMin = settings.JogSpeedMmPerMin;
        JobProgressText = "Ready";
        GrblStateText = "Disconnected";
        GrblStateBrush = Brushes.Gray;
        MachinePosText = "MPos: 0.00, 0.00";
        WorkPosText = "WPos: 0.00, 0.00";
        ConsoleInput = string.Empty;

        _uiBatcher = new GrblUiFlushBatcher(
            dispatch: DispatchToUiThread,
            onFlush: ApplyUiFlushBatch,
            flushIntervalMs: GrblUiFlushBatcher.DefaultFlushIntervalMs);

        AvailablePorts.Add(SerialGrblTransport.VirtualPortName);
        SelectedPort = SerialGrblTransport.VirtualPortName;

        _grbl.StatusUpdated += OnGrblStatusUpdated;
        _grbl.LogAdded += OnGrblLogAdded;
        _grbl.AlarmOrErrorReceived += OnGrblAlarmOrErrorReceived;
    }

    public void AppendConsole(string line)
    {
        _uiBatcher.EnqueueLine(line);
    }

    private static void DispatchToUiThread(Action action)
    {
        var disp = Application.Current?.Dispatcher;
        if (disp != null && !disp.CheckAccess())
        {
            disp.BeginInvoke(action);
        }
        else
        {
            action();
        }
    }

    private void ApplyUiFlushBatch(IReadOnlyList<string> lines, JobProgress? progress)
    {
        if (lines.Count > 0)
        {
            _consoleLines.AppendBatch(lines, MaxConsoleLines);
        }

        if (progress != null)
        {
            JobProgressPercent = progress.Percent;
            JobProgressText = string.Format(
                CultureInfo.InvariantCulture,
                "{0}/{1} ({2:0.0}%)",
                progress.CompletedLines,
                progress.TotalLines,
                progress.Percent);
        }
    }

    private void OnGrblAlarmOrErrorReceived(string msg)
    {
        _uiBatcher.EnqueueLine($"[ALERT] {msg}");
        _uiBatcher.RequestImmediateFlush();
    }

    [RelayCommand]
    public async Task RefreshPortsAsync()
    {
        var ports = await Task.Run(SerialGrblTransport.GetAvailablePorts);
        ApplyAvailablePorts(ports);
    }

    private void ApplyAvailablePorts(IReadOnlyList<string> ports)
    {
        void Update()
        {
            bool preferSavedPort = !_initialPortSelectionApplied &&
                string.Equals(SelectedPort, SerialGrblTransport.VirtualPortName, StringComparison.OrdinalIgnoreCase);
            _initialPortSelectionApplied = true;

            AvailablePorts.Clear();
            foreach (var p in ports) AvailablePorts.Add(p);
            if (preferSavedPort || SelectedPort == null || !AvailablePorts.Contains(SelectedPort))
            {
                SelectedPort = _settings.LastComPort != null && AvailablePorts.Contains(_settings.LastComPort)
                    ? _settings.LastComPort
                    : AvailablePorts.FirstOrDefault();
            }
        }

        var disp = Application.Current?.Dispatcher;
        if (disp != null && !disp.CheckAccess())
            disp.Invoke(Update);
        else
            Update();
    }

    [RelayCommand]
    private async Task ToggleConnectAsync()
    {
        if (IsConnected)
        {
            await _grbl.DisconnectAsync();
            IsConnected = false;
            IsLaserFiring = false;
            IsMistCoolantActive = false;
            IsFloodCoolantActive = false;
            NotifyLaserHeadState(null, false);
            return;
        }

        if (string.IsNullOrEmpty(SelectedPort)) return;
        try
        {
            var machine = _getMachine();
            await _grbl.ConnectAsync(SelectedPort, machine.BaudRate, GrblConnectionOptions.FromProfile(machine));
            IsConnected = true;
            _settings.LastComPort = SelectedPort;
            _store.SaveSettings(_settings);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError($"Could not connect to {SelectedPort}: {ex.Message}", "Connection Error");
        }
    }

    public async Task TryAutoConnectOnStartupAsync()
    {
        await RefreshPortsAsync();

        if (IsConnected) return;
        var machine = _getMachine();
        if (!machine.AutoConnectOnStartup) return;

        string? targetPort = SerialGrblTransport.ResolveAutoConnectPort(AvailablePorts, _settings.LastComPort);
        if (string.IsNullOrEmpty(targetPort))
        {
            int realCount = AvailablePorts.Count(p =>
                !string.Equals(p, SerialGrblTransport.VirtualPortName, StringComparison.OrdinalIgnoreCase));
            if (realCount > 1)
            {
                AppendConsole("[INFO] Auto-connect skipped: multiple COM ports detected and last port not found.");
            }
            return;
        }

        SelectedPort = targetPort;
        try
        {
            await _grbl.ConnectAsync(targetPort, machine.BaudRate, GrblConnectionOptions.FromProfile(machine));
            IsConnected = true;
            _settings.LastComPort = targetPort;
            _store.SaveSettings(_settings);
        }
        catch (Exception ex)
        {
            AppendConsole($"[INFO] Auto-connect to {targetPort} failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private Task JogAsync(string dir)
    {
        if (!IsConnected) return Task.CompletedTask;
        double s = Math.Max(0.05, JogStepMm);
        var (dx, dy) = dir switch
        {
            "N" => (0.0, s),
            "S" => (0.0, -s),
            "E" => (s, 0.0),
            "W" => (-s, 0.0),
            "NE" => (s, s),
            "NW" => (-s, s),
            "SE" => (s, -s),
            "SW" => (-s, -s),
            _ => (0.0, 0.0)
        };
        return _grbl.JogAsync(dx, dy, JogSpeedMmPerMin);
    }

    [RelayCommand]
    private async Task HomeAsync()
    {
        if (!IsConnected) return;
        var machine = _getMachine();
        if (!_dialogs.ConfirmWarning(
                $"Run homing cycle ($H) on \"{machine.Name}\" ({SelectedPort ?? "connected port"})?\n\nEnsure the laser head path is clear and limit switches are unobstructed.",
                "Confirm Homing ($H)"))
        {
            return;
        }

        await _grbl.HomeAsync();
    }

    [RelayCommand]
    private Task UnlockAsync() => IsConnected ? _grbl.UnlockAsync() : Task.CompletedTask;

    [RelayCommand]
    private Task SetOriginAsync() => IsConnected ? _grbl.SetOriginAsync() : Task.CompletedTask;

    [RelayCommand]
    private Task GoToOriginAsync() => IsConnected ? _grbl.GoToOriginAsync() : Task.CompletedTask;

    [RelayCommand]
    private Task EnableMistCoolantAsync() => IsConnected ? _grbl.SendAirAssistMistOnAsync() : Task.CompletedTask;

    [RelayCommand]
    private Task EnableFloodCoolantAsync() => IsConnected ? _grbl.SendAirAssistFloodOnAsync() : Task.CompletedTask;

    [RelayCommand]
    private Task DisableCoolantAsync() => IsConnected ? _grbl.SendAirAssistOffAsync() : Task.CompletedTask;

    [RelayCommand]
    private async Task ToggleFireLaserAsync()
    {
        if (!IsConnected)
        {
            IsLaserFiring = false;
            return;
        }

        var machine = _getMachine();
        if (IsLaserFiring)
        {
            if (!_dialogs.ConfirmWarning(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Turn ON the focus laser at {0:0.#}% power on \"{1}\" ({2})?\n\nEnsure safety eyewear is worn and the work area is clear.",
                        machine.FirePowerPercent,
                        machine.Name,
                        SelectedPort ?? "connected port"),
                    "Confirm Focus Laser Fire"))
            {
                IsLaserFiring = false;
                return;
            }
        }

        await _grbl.SetFireLaserAsync(IsLaserFiring, machine.FirePowerPercent, machine);
        _lastLaserIsFiring = IsLaserFiring;
        _hasLastLaserHeadState = true;
        LaserHeadMoved?.Invoke(null, IsLaserFiring);
    }

    public void ApplyMachineProfile(MachineProfile profile)
    {
        _grbl.UpdateOptions(GrblConnectionOptions.FromProfile(profile));
    }

    private async Task ExecuteMachineRunAsync(
        string limitWarningPrefix,
        bool resetJobState,
        Func<LaserDocument, MachineProfile, CancellationToken, Task> executeWorkflow,
        Action<Exception> onUnexpectedError)
    {
        if (!IsConnected || IsJobRunning) return;
        var docSnapshot = _getDocument().Clone();
        var machineSnapshot = _getMachine().Clone();
        _grbl.UpdateOptions(GrblConnectionOptions.FromProfile(machineSnapshot));

        var cts = new CancellationTokenSource();
        _jobRunCts = cts;
        var token = cts.Token;

        IsJobRunning = true;
        if (resetJobState)
        {
            IsJobPaused = false;
            JobProgressPercent = 0;
        }
        JobProgressText = "Generating toolpath...";

        try
        {
            await executeWorkflow(docSnapshot, machineSnapshot, token);
        }
        catch (ToolpathLimitExceededException ex)
        {
            AppendConsole($"[WARN] {limitWarningPrefix} blocked: {ex.Message}");
            _uiBatcher.FlushNow();
            JobProgressText = "Ready";
            _dialogs.ShowError(ex.Message, "Toolpath Limit Exceeded");
        }
        catch (OperationCanceledException)
        {
            _uiBatcher.FlushNow();
            if (!string.Equals(JobProgressText, "E-STOP", StringComparison.Ordinal))
            {
                JobProgressText = "Stopped";
            }
        }
        catch (Exception ex)
        {
            onUnexpectedError(ex);
        }
        finally
        {
            _uiBatcher.FlushNow();
            IsJobRunning = false;
            if (resetJobState)
            {
                IsJobPaused = false;
            }
            if (ReferenceEquals(_jobRunCts, cts))
            {
                _jobRunCts = null;
            }
            cts.Dispose();
        }
    }

    [RelayCommand]
    private Task RunFrameAsync()
    {
        return ExecuteMachineRunAsync(
            limitWarningPrefix: "Frame",
            resetJobState: false,
            executeWorkflow: async (docSnapshot, machineSnapshot, token) =>
            {
                var (job, frameGcode) = await Task.Run(() =>
                {
                    var generated = _generateToolpath(docSnapshot, machineSnapshot, token);
                    var gcode = generated.Bounds.IsEmpty
                        ? new List<string>()
                        : GCodeEmitter.GenerateFrameGCode(generated.Bounds, machineSnapshot, docSnapshot.OriginMode, docSnapshot.JobAnchor);
                    return (generated, gcode);
                }, token);

                token.ThrowIfCancellationRequested();

                if (job.Bounds.IsEmpty)
                {
                    JobProgressText = "Ready";
                    _dialogs.ShowInfo("No enabled shapes to frame.", "Frame");
                    return;
                }

                if (!_dialogs.ConfirmWarning(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Run frame trace ({0:0.0} × {1:0.0} mm) on \"{2}\" ({3}) at {4:0.#}% power?\n\nEnsure the work area is clear and safety eyewear is worn.",
                            job.Bounds.Width,
                            job.Bounds.Height,
                            machineSnapshot.Name,
                            SelectedPort ?? "connected port",
                            machineSnapshot.FramePowerPercent),
                        "Confirm Frame Bounds"))
                {
                    JobProgressText = "Ready";
                    return;
                }

                token.ThrowIfCancellationRequested();

                JobProgressText = "Framing...";
                await _grbl.RunFrameAsync(frameGcode, token);
                JobProgressText = "Frame complete";
            },
            onUnexpectedError: ex => AppendConsole($"Frame error: {ex.Message}"));
    }

    [RelayCommand]
    private Task StartJobAsync()
    {
        return ExecuteMachineRunAsync(
            limitWarningPrefix: "Job",
            resetJobState: true,
            executeWorkflow: async (docSnapshot, machineSnapshot, token) =>
            {
                var job = await Task.Run(() => _generateToolpath(docSnapshot, machineSnapshot, token), token);

                token.ThrowIfCancellationRequested();

                if (job.Moves.Count == 0)
                {
                    JobProgressText = "Ready";
                    _dialogs.ShowInfo("Nothing to cut/engrave.", "Start Job");
                    return;
                }

                var summary = BuildPreBurnSummary(job, docSnapshot, machineSnapshot);
                if (!_dialogs.ShowPreBurnConfirmation(summary))
                {
                    JobProgressText = "Ready";
                    return;
                }

                token.ThrowIfCancellationRequested();

                JobProgressText = "Generating G-code...";
                var gcode = await Task.Run(
                    () => GCodeEmitter.Emit(job, machineSnapshot, docSnapshot.OriginMode, docSnapshot.JobAnchor, token),
                    token);

                token.ThrowIfCancellationRequested();

                bool usesNativeAirAssist = job.LayerAirAssistModes.Values.Any(m => m != AirAssistMode.Off);
                string portName = SelectedPort ?? "Unknown";
                TimeSpan webhookTimeout = TimeSpan.FromSeconds(
                    MachineProfileLimits.ClampWebhookTimeoutSeconds(machineSnapshot.JobWebhookTimeoutSeconds));
                bool webhooksEnabled = machineSnapshot.EnableJobWebhooks;
                string webhookUrl = machineSnapshot.JobWebhookUrl;
                bool hasWebhookUrl = !string.IsNullOrWhiteSpace(webhookUrl);

                var jobContext = new ActiveJobContext();
                _activeJobContext = jobContext;
                bool startWebhookAttempted = false;
                bool jobExecutionStarted = false;

                try
                {
                    if (webhooksEnabled)
                    {
                        if (!hasWebhookUrl)
                        {
                            if (machineSnapshot.AbortJobOnStartWebhookFailure)
                            {
                                AppendConsole("[ERROR] Start webhook aborted job: Webhook URL is empty.");
                                _uiBatcher.FlushNow();
                                JobProgressText = "Error";
                                _dialogs.ShowError(
                                    "Job lifecycle webhooks are enabled, but the Webhook URL is empty. Configure a valid URL in Machine Settings or disable webhooks.",
                                    "Start Webhook Failed");
                                return;
                            }

                            AppendConsole("[WARN] Job lifecycle webhooks are enabled, but the Webhook URL is empty (continuing).");
                        }
                        else
                        {
                            JobProgressText = "Sending start webhook...";
                            startWebhookAttempted = true;
                            var startPayload = BuildWebhookPayload(
                                JobWebhookEvent.JobStart,
                                machineSnapshot.Name,
                                portName,
                                docSnapshot.OriginMode,
                                job,
                                usesNativeAirAssist,
                                reason: null);
                            var startResult = await _webhookClient.SendAsync(
                                webhookUrl,
                                JobWebhookEvent.JobStart,
                                startPayload,
                                webhookTimeout,
                                token);

                            if (startResult.Succeeded)
                            {
                                AppendConsole($"[WEBHOOK] job_start delivered (HTTP {startResult.StatusCode}).");
                            }
                            else if (machineSnapshot.AbortJobOnStartWebhookFailure)
                            {
                                string msg = startResult.ErrorMessage ?? "Unknown webhook error.";
                                AppendConsole($"[ERROR] Start webhook failed (job aborted): {msg}");
                                _uiBatcher.FlushNow();
                                JobProgressText = "Error";
                                _dialogs.ShowError(
                                    $"Start webhook failed, so the job was not started:\n{msg}",
                                    "Start Webhook Failed");
                                return;
                            }
                            else
                            {
                                AppendConsole($"[WARN] Start webhook failed (continuing): {startResult.ErrorMessage}");
                            }
                        }
                    }

                    jobExecutionStarted = true;

                    if (machineSnapshot.HasHoming && machineSnapshot.HomeBeforeStart)
                    {
                        JobProgressText = "Homing...";
                        await _grbl.HomeAndWaitAsync(token);
                    }

                    await _grbl.StreamJobAsync(gcode, _uiBatcher, token);
                    JobProgressText = "Waiting for machine to finish...";
                    await _grbl.WaitForIdleAsync(token);

                    if (webhooksEnabled && hasWebhookUrl)
                    {
                        JobProgressText = "Sending end webhook...";
                        await SendTerminalWebhookAsync(
                            webhookUrl,
                            JobWebhookEvent.JobEnd,
                            machineSnapshot.Name,
                            portName,
                            docSnapshot.OriginMode,
                            job,
                            usesNativeAirAssist,
                            webhookTimeout,
                            reason: null);
                    }

                    _uiBatcher.FlushNow();
                    JobProgressText = "Job complete";
                }
                catch (OperationCanceledException)
                {
                    if (webhooksEnabled && hasWebhookUrl && (jobExecutionStarted || (startWebhookAttempted && jobContext.EmergencyStopRequested)))
                    {
                        var terminalEvent = jobContext.EmergencyStopRequested
                            ? JobWebhookEvent.JobEStop
                            : JobWebhookEvent.JobError;
                        string reason = jobContext.EmergencyStopRequested
                            ? "Emergency stop triggered"
                            : "Job cancelled";
                        await SendTerminalWebhookAsync(
                            webhookUrl,
                            terminalEvent,
                            machineSnapshot.Name,
                            portName,
                            docSnapshot.OriginMode,
                            job,
                            usesNativeAirAssist,
                            webhookTimeout,
                            reason);
                    }
                    throw;
                }
                catch (Exception ex)
                {
                    if (webhooksEnabled && hasWebhookUrl && jobExecutionStarted)
                    {
                        await SendTerminalWebhookAsync(
                            webhookUrl,
                            JobWebhookEvent.JobError,
                            machineSnapshot.Name,
                            portName,
                            docSnapshot.OriginMode,
                            job,
                            usesNativeAirAssist,
                            webhookTimeout,
                            reason: ex.Message);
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
            },
            onUnexpectedError: ex =>
            {
                _uiBatcher.FlushNow();
                JobProgressText = "Error";
                _dialogs.ShowError($"Job stopped with error: {ex.Message}", "GRBL Error");
            });
    }

    private static JobWebhookPayload BuildWebhookPayload(
        JobWebhookEvent webhookEvent,
        string machineName,
        string portName,
        OriginMode originMode,
        ToolpathJob job,
        bool usesNativeAirAssist,
        string? reason) => new(
        Event: webhookEvent.ToEventName(),
        TimestampUtc: DateTimeOffset.UtcNow,
        MachineName: machineName,
        PortName: portName,
        OriginMode: originMode.ToString(),
        MoveCount: job.Moves.Count,
        EstimatedDurationSeconds: Math.Round(job.EstimatedDuration.TotalSeconds, 1),
        UsesNativeAirAssist: usesNativeAirAssist,
        Reason: reason);

    private async Task SendTerminalWebhookAsync(
        string webhookUrl,
        JobWebhookEvent webhookEvent,
        string machineName,
        string portName,
        OriginMode originMode,
        ToolpathJob job,
        bool usesNativeAirAssist,
        TimeSpan timeout,
        string? reason)
    {
        try
        {
            var payload = BuildWebhookPayload(
                webhookEvent,
                machineName,
                portName,
                originMode,
                job,
                usesNativeAirAssist,
                reason);
            var result = await _webhookClient.SendAsync(
                webhookUrl,
                webhookEvent,
                payload,
                timeout,
                CancellationToken.None);
            if (result.Succeeded)
            {
                AppendConsole($"[WEBHOOK] {webhookEvent.ToEventName()} delivered (HTTP {result.StatusCode}).");
            }
            else
            {
                AppendConsole($"[WARN] {webhookEvent.ToEventName()} webhook failed: {result.ErrorMessage}");
            }
        }
        catch (Exception ex)
        {
            AppendConsole($"[WARN] {webhookEvent.ToEventName()} webhook failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private void PauseResumeJob()
    {
        if (!IsConnected) return;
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
        _uiBatcher.FlushNow();
    }

    [RelayCommand]
    private async Task EmergencyStopAsync()
    {
        if (_activeJobContext is { } activeJob)
        {
            activeJob.EmergencyStopRequested = true;
        }

        var jobRunCts = _jobRunCts;
        if (jobRunCts != null)
        {
            try
            {
                await jobRunCts.CancelAsync();
            }
            catch (ObjectDisposedException)
            {
            }
        }
        IsLaserFiring = false;
        IsMistCoolantActive = false;
        IsFloodCoolantActive = false;
        IsJobRunning = false;
        IsJobPaused = false;
        JobProgressText = "E-STOP";
        await _grbl.EmergencyStopAsync();
        _uiBatcher.FlushNow();
        JobProgressText = "E-STOP";
    }

    [RelayCommand]
    private async Task SendConsoleCommandAsync()
    {
        string cmd = ConsoleInput.Trim();
        if (string.IsNullOrEmpty(cmd)) return;
        _consoleHistory.Add(cmd);
        _consoleHistoryIdx = _consoleHistory.Count;
        ConsoleInput = string.Empty;
        if (IsConnected)
        {
            await _grbl.SendRawCommandAsync(cmd);
        }
        else
        {
            AppendConsole("[Not connected]");
        }

        if (!IsJobRunning)
        {
            _uiBatcher.FlushNow();
        }
    }

    public void ConsoleHistoryUp()
    {
        if (_consoleHistory.Count == 0) return;
        _consoleHistoryIdx = Math.Max(0, _consoleHistoryIdx - 1);
        ConsoleInput = _consoleHistory[_consoleHistoryIdx];
    }

    public void ConsoleHistoryDown()
    {
        if (_consoleHistory.Count == 0) return;
        _consoleHistoryIdx = Math.Min(_consoleHistory.Count, _consoleHistoryIdx + 1);
        ConsoleInput = _consoleHistoryIdx < _consoleHistory.Count ? _consoleHistory[_consoleHistoryIdx] : string.Empty;
    }

    private void OnGrblStatusUpdated(GrblStatus s)
    {
        Application.Current?.Dispatcher.BeginInvoke(() => ApplyGrblStatus(s));
    }

    internal void ApplyGrblStatus(GrblStatus s)
    {
        GrblStateText = s.State.ToString();
        GrblStateBrush = s.State switch
        {
            GrblState.Idle => Brushes.LimeGreen,
            GrblState.Run or GrblState.Jog or GrblState.Home => Brushes.DodgerBlue,
            GrblState.Hold => Brushes.Orange,
            GrblState.Alarm or GrblState.Door => Brushes.Red,
            _ => Brushes.Gray
        };
        MachinePosText = string.Format(CultureInfo.InvariantCulture, "MPos: {0:0.00}, {1:0.00}", s.MachinePos.X, s.MachinePos.Y);
        WorkPosText = string.Format(CultureInfo.InvariantCulture, "WPos: {0:0.00}, {1:0.00}", s.WorkPos.X, s.WorkPos.Y);
        IsMistCoolantActive = s.MistCoolantActive;
        IsFloodCoolantActive = s.FloodCoolantActive;

        Point2D? headPos = s.State == GrblState.Disconnected
            ? null
            : _getDocument().OriginMode == OriginMode.AbsoluteCoords
                ? new Point2D(s.MachinePos.X, s.MachinePos.Y)
                : new Point2D(s.WorkPos.X, s.WorkPos.Y);

        bool firing = s.SpindleS > 0 || IsLaserFiring;
        NotifyLaserHeadState(headPos, firing);
    }

    private void NotifyLaserHeadState(Point2D? headPos, bool firing)
    {
        if (_hasLastLaserHeadState && _lastLaserHeadPos == headPos && _lastLaserIsFiring == firing)
        {
            return;
        }

        _hasLastLaserHeadState = true;
        _lastLaserHeadPos = headPos;
        _lastLaserIsFiring = firing;
        LaserHeadMoved?.Invoke(headPos, firing);
    }

    private PreBurnSummary BuildPreBurnSummary(ToolpathJob job, LaserDocument doc, MachineProfile machine)
    {
        int peakPowerS = 0;
        foreach (var move in job.Moves)
        {
            if (move.PowerS > peakPowerS)
            {
                peakPowerS = move.PowerS;
            }
        }

        double peakPowerPercent = machine.MaxSValue > 0
            ? Math.Clamp(peakPowerS * 100.0 / machine.MaxSValue, 0.0, 100.0)
            : 0.0;

        string sanitizedStart = MachineProfileLimits.SanitizeCustomGCode(machine.JobStartGCode, string.Empty);
        string sanitizedEnd = MachineProfileLimits.SanitizeCustomGCode(machine.JobEndGCode, string.Empty);
        string? customStartGCode = MachineProfileLimits.IsNonDefaultJobStartGCode(sanitizedStart)
            ? sanitizedStart
            : null;
        string? customEndGCode = MachineProfileLimits.IsNonDefaultJobEndGCode(sanitizedEnd)
            ? sanitizedEnd
            : null;

        var warnings = job.Warnings.ToList();
        if (customStartGCode is not null || customEndGCode is not null)
        {
            warnings.Add("Custom Job Start/End G-code is active for this machine profile. Review the custom commands below before starting.");
        }

        return new PreBurnSummary(
            MachineProfileName: machine.Name,
            PortName: SelectedPort ?? "Unknown",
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

    private void OnGrblLogAdded(GrblLogEntry entry)
    {
        _uiBatcher.EnqueueLog(entry);
    }

    public void Dispose()
    {
        _grbl.StatusUpdated -= OnGrblStatusUpdated;
        _grbl.LogAdded -= OnGrblLogAdded;
        _grbl.AlarmOrErrorReceived -= OnGrblAlarmOrErrorReceived;
        _jobRunCts?.Cancel();
        _jobRunCts?.Dispose();
        _uiBatcher.Dispose();
        _grbl.Dispose();
    }
}
