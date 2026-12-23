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
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeamScribe.App.ViewModels;

public partial class MachineControlViewModel : ObservableObject, IDisposable
{
    private const int MaxConsoleLines = 500;

    private readonly GrblController _grbl = new();
    private readonly Func<LaserDocument, MachineProfile, CancellationToken, ToolpathJob> _generateToolpath;
    private readonly Func<LaserDocument> _getDocument;
    private readonly Func<MachineProfile> _getMachine;
    private readonly AppSettings _settings;
    private readonly JsonStore _store;
    private readonly IDialogService _dialogs;
    private readonly List<string> _consoleHistory = new();
    private readonly BatchObservableCollection<string> _consoleLines = new();
    private readonly GrblUiFlushBatcher _uiBatcher;

    private CancellationTokenSource? _jobRunCts;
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
        : this(getDocument, getMachine, settings, store, dialogs, generateToolpath: null)
    {
    }

    internal MachineControlViewModel(
        Func<LaserDocument> getDocument,
        Func<MachineProfile> getMachine,
        AppSettings settings,
        JsonStore store,
        IDialogService dialogs,
        Func<LaserDocument, MachineProfile, CancellationToken, ToolpathJob>? generateToolpath)
    {
        _getDocument = getDocument;
        _getMachine = getMachine;
        _settings = settings;
        _store = store;
        _dialogs = dialogs;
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
    private Task HomeAsync() => IsConnected ? _grbl.HomeAsync() : Task.CompletedTask;

    [RelayCommand]
    private Task UnlockAsync() => IsConnected ? _grbl.UnlockAsync() : Task.CompletedTask;

    [RelayCommand]
    private Task SetOriginAsync() => IsConnected ? _grbl.SetOriginAsync() : Task.CompletedTask;

    [RelayCommand]
    private Task GoToOriginAsync() => IsConnected ? _grbl.GoToOriginAsync() : Task.CompletedTask;

    [RelayCommand]
    private async Task ToggleFireLaserAsync()
    {
        if (!IsConnected)
        {
            IsLaserFiring = false;
            return;
        }
        await _grbl.SetFireLaserAsync(IsLaserFiring, _getMachine().FirePowerPercent, _getMachine());
        _lastLaserIsFiring = IsLaserFiring;
        _hasLastLaserHeadState = true;
        LaserHeadMoved?.Invoke(null, IsLaserFiring);
    }

    public void ApplyMachineProfile(MachineProfile profile)
    {
        _grbl.UpdateOptions(GrblConnectionOptions.FromProfile(profile));
    }

    [RelayCommand]
    private async Task RunFrameAsync()
    {
        if (!IsConnected || IsJobRunning) return;
        var docSnapshot = _getDocument().Clone();
        var machineSnapshot = _getMachine().Clone();
        _grbl.UpdateOptions(GrblConnectionOptions.FromProfile(machineSnapshot));

        var cts = new CancellationTokenSource();
        _jobRunCts = cts;
        var token = cts.Token;

        IsJobRunning = true;
        JobProgressText = "Generating toolpath...";
        try
        {
            ToolpathJob job;
            List<string> frameGcode;
            try
            {
                (job, frameGcode) = await Task.Run(() =>
                {
                    var generated = _generateToolpath(docSnapshot, machineSnapshot, token);
                    var gcode = generated.Bounds.IsEmpty
                        ? new List<string>()
                        : GCodeEmitter.GenerateFrameGCode(generated.Bounds, machineSnapshot, docSnapshot.OriginMode, docSnapshot.JobAnchor);
                    return (generated, gcode);
                }, token);
            }
            catch (ToolpathLimitExceededException ex)
            {
                AppendConsole($"[WARN] Frame blocked: {ex.Message}");
                _uiBatcher.FlushNow();
                JobProgressText = "Ready";
                _dialogs.ShowError(ex.Message, "Toolpath Limit Exceeded");
                return;
            }

            token.ThrowIfCancellationRequested();

            if (job.Bounds.IsEmpty)
            {
                JobProgressText = "Ready";
                _dialogs.ShowInfo("No enabled shapes to frame.", "Frame");
                return;
            }

            JobProgressText = "Framing...";
            await _grbl.RunFrameAsync(frameGcode);
            JobProgressText = "Frame complete";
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
            AppendConsole($"Frame error: {ex.Message}");
        }
        finally
        {
            _uiBatcher.FlushNow();
            IsJobRunning = false;
            if (ReferenceEquals(_jobRunCts, cts))
            {
                _jobRunCts = null;
            }
            cts.Dispose();
        }
    }

    [RelayCommand]
    private async Task StartJobAsync()
    {
        if (!IsConnected || IsJobRunning) return;
        var docSnapshot = _getDocument().Clone();
        var machineSnapshot = _getMachine().Clone();
        _grbl.UpdateOptions(GrblConnectionOptions.FromProfile(machineSnapshot));

        var cts = new CancellationTokenSource();
        _jobRunCts = cts;
        var token = cts.Token;

        IsJobRunning = true;
        IsJobPaused = false;
        JobProgressPercent = 0;
        JobProgressText = "Generating toolpath...";

        try
        {
            ToolpathJob job;
            try
            {
                job = await Task.Run(() => _generateToolpath(docSnapshot, machineSnapshot, token), token);
            }
            catch (ToolpathLimitExceededException ex)
            {
                AppendConsole($"[WARN] Job blocked: {ex.Message}");
                _uiBatcher.FlushNow();
                JobProgressText = "Ready";
                _dialogs.ShowError(ex.Message, "Toolpath Limit Exceeded");
                return;
            }

            token.ThrowIfCancellationRequested();

            if (job.Moves.Count == 0)
            {
                JobProgressText = "Ready";
                _dialogs.ShowInfo("Nothing to cut/engrave.", "Start Job");
                return;
            }

            if (job.Warnings.Count > 0 &&
                !_dialogs.ConfirmWarning(string.Join(Environment.NewLine, job.Warnings) + "\n\nContinue anyway?", "Toolpath Warnings"))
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

            if (machineSnapshot.HasHoming && machineSnapshot.HomeBeforeStart)
            {
                JobProgressText = "Homing...";
                await _grbl.HomeAndWaitAsync(token);
            }

            await _grbl.StreamJobAsync(gcode, _uiBatcher, token);
            _uiBatcher.FlushNow();
            JobProgressText = "Job complete";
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
            _uiBatcher.FlushNow();
            JobProgressText = "Error";
            _dialogs.ShowError($"Job stopped with error: {ex.Message}", "GRBL Error");
        }
        finally
        {
            _uiBatcher.FlushNow();
            IsJobRunning = false;
            IsJobPaused = false;
            if (ReferenceEquals(_jobRunCts, cts))
            {
                _jobRunCts = null;
            }
            cts.Dispose();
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
