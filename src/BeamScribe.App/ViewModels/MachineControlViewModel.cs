using System.Collections.ObjectModel;
using System.Globalization;
using BeamScribe.App.Services;
using BeamScribe.App.Workflows;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Grbl;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeamScribe.App.ViewModels;

public sealed partial class MachineControlViewModel : ObservableObject, IDisposable
{
    private const int MaxConsoleLines = 500;

    private readonly IWorkspaceSession _session;
    private readonly IGrblController _grbl;
    private readonly IJsonStore _store;
    private readonly IJobExecutionService _jobExecution;
    private readonly IUiDispatcher _dispatcher;
    private readonly IUserPromptService _prompts;
    private readonly ConsoleHistoryBuffer _consoleHistory = new();
    private readonly BatchObservableCollection<string> _consoleLines = new();
    private readonly GrblUiFlushBatcher _uiBatcher;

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
    [ObservableProperty] public partial GrblState CurrentGrblState { get; set; }
    [ObservableProperty] public partial string MachinePosText { get; set; }
    [ObservableProperty] public partial string WorkPosText { get; set; }
    [ObservableProperty] public partial string ConsoleInput { get; set; }

    public double[] JogStepPresets { get; } = { 0.1, 1.0, 5.0, 10.0, 50.0 };

    public event Action<Point2D?, bool>? LaserHeadMoved;

    public MachineControlViewModel(
        IWorkspaceSession session,
        IGrblController grbl,
        IJsonStore store,
        IJobExecutionService jobExecution,
        IUiDispatcher dispatcher,
        IUserPromptService prompts)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(grbl);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(jobExecution);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(prompts);

        _session = session;
        _grbl = grbl;
        _store = store;
        _jobExecution = jobExecution;
        _dispatcher = dispatcher;
        _prompts = prompts;

        JogStepMm = _session.Settings.JogStepMm;
        JogSpeedMmPerMin = _session.Settings.JogSpeedMmPerMin;
        JobProgressText = "Ready";
        GrblStateText = "Disconnected";
        CurrentGrblState = GrblState.Disconnected;
        MachinePosText = "MPos: 0.00, 0.00";
        WorkPosText = "WPos: 0.00, 0.00";
        ConsoleInput = string.Empty;

        _uiBatcher = new GrblUiFlushBatcher(
            dispatch: _dispatcher.BeginInvoke,
            onFlush: ApplyUiFlushBatch,
            flushIntervalMs: GrblUiFlushBatcher.DefaultFlushIntervalMs);

        AvailablePorts.Add(SerialGrblTransport.VirtualPortName);
        SelectedPort = SerialGrblTransport.VirtualPortName;

        _grbl.StatusUpdated += OnGrblStatusUpdated;
        _grbl.LogAdded += OnGrblLogAdded;
        _grbl.AlarmOrErrorReceived += OnGrblAlarmOrErrorReceived;

        _jobExecution.StateChanged += SyncFromJobExecution;
        _jobExecution.LogMessage += AppendConsole;
        _jobExecution.FlushRequested += _uiBatcher.FlushNow;
        _jobExecution.ResetJobIndicatorsRequested += () => JobProgressPercent = 0;
    }

    public void AppendConsole(string line) => _uiBatcher.EnqueueLine(line);

    private void SyncFromJobExecution()
    {
        IsJobRunning = _jobExecution.IsJobRunning;
        IsJobPaused = _jobExecution.IsJobPaused;
        JobProgressText = _jobExecution.ProgressText;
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

    private void ApplyAvailablePorts(IReadOnlyList<string> ports) =>
        _dispatcher.Invoke(() =>
        {
            bool preferSavedPort = !_initialPortSelectionApplied &&
                string.Equals(SelectedPort, SerialGrblTransport.VirtualPortName, StringComparison.OrdinalIgnoreCase);
            _initialPortSelectionApplied = true;

            AvailablePorts.Clear();
            foreach (var p in ports) AvailablePorts.Add(p);
            if (preferSavedPort || SelectedPort == null || !AvailablePorts.Contains(SelectedPort))
            {
                SelectedPort = _session.Settings.LastComPort != null && AvailablePorts.Contains(_session.Settings.LastComPort)
                    ? _session.Settings.LastComPort
                    : AvailablePorts.FirstOrDefault();
            }
        });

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
            var machine = _session.ActiveMachine;
            await _grbl.ConnectAsync(SelectedPort, machine.BaudRate, GrblConnectionOptions.FromProfile(machine));
            IsConnected = true;
            _session.Settings.LastComPort = SelectedPort;
            _store.SaveSettings(_session.Settings);
        }
        catch (Exception ex)
        {
            _prompts.ShowError($"Could not connect to {SelectedPort}: {ex.Message}", "Connection Error");
        }
    }

    public async Task TryAutoConnectOnStartupAsync()
    {
        await RefreshPortsAsync();
        if (IsConnected) return;

        var machine = _session.ActiveMachine;
        if (!machine.AutoConnectOnStartup) return;

        string? targetPort = SerialGrblTransport.ResolveAutoConnectPort(AvailablePorts, _session.Settings.LastComPort);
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
            _session.Settings.LastComPort = targetPort;
            _store.SaveSettings(_session.Settings);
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
        var machine = _session.ActiveMachine;
        if (!_prompts.ConfirmWarning(
                $"Run homing cycle ($H) on \"{machine.Name}\" ({SelectedPort ?? "connected port"})?\n\nEnsure the laser head path is clear and limit switches are unobstructed.",
                "Confirm Homing ($H)"))
        {
            return;
        }
        await _grbl.HomeAsync();
    }

    [RelayCommand] private Task UnlockAsync() => IsConnected ? _grbl.UnlockAsync() : Task.CompletedTask;
    [RelayCommand] private Task SetOriginAsync() => IsConnected ? _grbl.SetOriginAsync() : Task.CompletedTask;
    [RelayCommand] private Task GoToOriginAsync() => IsConnected ? _grbl.GoToOriginAsync() : Task.CompletedTask;
    [RelayCommand] private Task EnableMistCoolantAsync() => IsConnected ? _grbl.SendAirAssistMistOnAsync() : Task.CompletedTask;
    [RelayCommand] private Task EnableFloodCoolantAsync() => IsConnected ? _grbl.SendAirAssistFloodOnAsync() : Task.CompletedTask;
    [RelayCommand] private Task DisableCoolantAsync() => IsConnected ? _grbl.SendAirAssistOffAsync() : Task.CompletedTask;

    [RelayCommand]
    private async Task ToggleFireLaserAsync()
    {
        if (!IsConnected)
        {
            IsLaserFiring = false;
            return;
        }

        var machine = _session.ActiveMachine;
        if (IsLaserFiring && !_prompts.ConfirmWarning(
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

        await _grbl.SetFireLaserAsync(IsLaserFiring, machine.FirePowerPercent, machine);
        _lastLaserIsFiring = IsLaserFiring;
        _hasLastLaserHeadState = true;
        LaserHeadMoved?.Invoke(null, IsLaserFiring);
    }

    public void ApplyMachineProfile(MachineProfile profile) =>
        _grbl.UpdateOptions(GrblConnectionOptions.FromProfile(profile));

    [RelayCommand]
    private Task RunFrameAsync() => IsConnected ? _jobExecution.RunFrameAsync(SelectedPort) : Task.CompletedTask;

    [RelayCommand]
    private Task StartJobAsync() => IsConnected ? _jobExecution.StartJobAsync(SelectedPort, _uiBatcher) : Task.CompletedTask;

    [RelayCommand]
    private void PauseResumeJob()
    {
        if (IsConnected) _jobExecution.PauseResumeJob();
    }

    [RelayCommand]
    private async Task EmergencyStopAsync()
    {
        IsLaserFiring = false;
        IsMistCoolantActive = false;
        IsFloodCoolantActive = false;
        await _jobExecution.EmergencyStopAsync();
    }

    [RelayCommand]
    private async Task SendConsoleCommandAsync()
    {
        string cmd = ConsoleInput.Trim();
        if (string.IsNullOrEmpty(cmd)) return;
        _consoleHistory.Add(cmd);
        ConsoleInput = string.Empty;
        if (IsConnected) await _grbl.SendRawCommandAsync(cmd);
        else AppendConsole("[Not connected]");

        if (!IsJobRunning) _uiBatcher.FlushNow();
    }

    public void ConsoleHistoryUp()
    {
        if (_consoleHistory.MoveUp() is { } cmd) ConsoleInput = cmd;
    }

    public void ConsoleHistoryDown()
    {
        if (_consoleHistory.MoveDown() is { } cmd) ConsoleInput = cmd;
    }

    private void OnGrblStatusUpdated(GrblStatus s) => _dispatcher.BeginInvoke(() => ApplyGrblStatus(s));

    internal void ApplyGrblStatus(GrblStatus s)
    {
        GrblStateText = s.State.ToString();
        CurrentGrblState = s.State;
        MachinePosText = string.Format(CultureInfo.InvariantCulture, "MPos: {0:0.00}, {1:0.00}", s.MachinePos.X, s.MachinePos.Y);
        WorkPosText = string.Format(CultureInfo.InvariantCulture, "WPos: {0:0.00}, {1:0.00}", s.WorkPos.X, s.WorkPos.Y);
        IsMistCoolantActive = s.MistCoolantActive;
        IsFloodCoolantActive = s.FloodCoolantActive;

        Point2D? headPos = s.State == GrblState.Disconnected
            ? null
            : _session.Document.OriginMode == OriginMode.AbsoluteCoords
                ? new Point2D(s.MachinePos.X, s.MachinePos.Y)
                : new Point2D(s.WorkPos.X, s.WorkPos.Y);

        NotifyLaserHeadState(headPos, s.SpindleS > 0 || IsLaserFiring);
    }

    private void NotifyLaserHeadState(Point2D? headPos, bool firing)
    {
        if (_hasLastLaserHeadState && _lastLaserHeadPos == headPos && _lastLaserIsFiring == firing) return;
        _hasLastLaserHeadState = true;
        _lastLaserHeadPos = headPos;
        _lastLaserIsFiring = firing;
        LaserHeadMoved?.Invoke(headPos, firing);
    }

    private void OnGrblLogAdded(GrblLogEntry entry) => _uiBatcher.EnqueueLog(entry);

    public void Dispose()
    {
        _grbl.StatusUpdated -= OnGrblStatusUpdated;
        _grbl.LogAdded -= OnGrblLogAdded;
        _grbl.AlarmOrErrorReceived -= OnGrblAlarmOrErrorReceived;
        _jobExecution.StateChanged -= SyncFromJobExecution;
        _jobExecution.LogMessage -= AppendConsole;
        _jobExecution.FlushRequested -= _uiBatcher.FlushNow;
        _jobExecution.Dispose();
        _uiBatcher.Dispose();
        _grbl.Dispose();
    }
}
