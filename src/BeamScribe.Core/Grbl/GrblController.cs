using System.Globalization;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Grbl;

public sealed class GrblController : IGrblController
{
    public const int MaxRxBufferBytes = 127;

    private readonly Lock _streamLock = new();
    private readonly Func<string, IGrblTransport> _transportFactory;
    private readonly TimeProvider _timeProvider;
    private readonly GrblStatusPoller _poller;
    private readonly GrblJobStreamer _streamer;
    private readonly GrblIdleWaiter _idleWaiter;
    private readonly GrblProtocolLineRouter _lineRouter;

    private IGrblTransport? _transport;
    private GrblConnectionOptions _options = new();
    private CancellationTokenSource? _jobCts;
    private volatile string? _lastStreamError;
    private volatile bool _disposed;

    public bool IsConnected => _transport is { IsConnected: true };
    public bool IsStreaming => _streamer.IsStreaming;
    public int CurrentRxBufferBytes => _streamer.CurrentRxBufferBytes;
    public int PeakRxBufferBytes => _streamer.PeakRxBufferBytes;
    public int PeakInFlightLines => _streamer.PeakInFlightLines;

    public GrblStatus CurrentStatus { get; private set; } = new(
        GrblState.Disconnected, default, default, default, 0, 0);

    public event Action<GrblStatus>? StatusUpdated;
    public event Action<GrblLogEntry>? LogAdded;
    public event Action<string>? AlarmOrErrorReceived;

    public GrblController(double simSpeedMultiplier = 1.0, Func<string, IGrblTransport>? transportFactory = null)
        : this(simSpeedMultiplier, transportFactory, timeProvider: null)
    {
    }

    internal GrblController(
        double simSpeedMultiplier,
        Func<string, IGrblTransport>? transportFactory,
        TimeProvider? timeProvider)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _transportFactory = transportFactory ?? (port =>
            port == SerialGrblTransport.VirtualPortName
                ? new VirtualGrblTransport(simSpeedMultiplier)
                : new SerialGrblTransport());

        _poller = new GrblStatusPoller(
            _timeProvider,
            () => _transport,
            () => _streamer is not { IsStreaming: true } || _options.PollStatusDuringJob);

        _streamer = new GrblJobStreamer(
            _streamLock,
            _timeProvider,
            () => CurrentStatus.State,
            () => _lastStreamError,
            () => _disposed,
            Log);

        _idleWaiter = new GrblIdleWaiter(
            _streamLock,
            _timeProvider,
            () => _transport is { IsConnected: true },
            () => CurrentStatus.State,
            () => _lastStreamError,
            () => _disposed,
            () => _poller.SendPollNow(),
            Log);

        _lineRouter = new GrblProtocolLineRouter(
            new GrblStatusParser(),
            status => UpdateStatus(status, fromTransport: true),
            ReleaseOnePendingLine,
            OnProtocolErrorOrAlarm,
            OnUnexpectedReset,
            () => _streamer.IsStreaming || _idleWaiter.IsWaitingForIdle,
            Log);
    }

    public Task ConnectAsync(string port, int baudRate, CancellationToken ct = default)
        => ConnectAsync(port, baudRate, options: null, ct);

    public async Task ConnectAsync(
        string port,
        int baudRate,
        GrblConnectionOptions? options,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await DisconnectAsync().ConfigureAwait(false);

        _options = NormalizeOptions(options ?? new GrblConnectionOptions());
        IGrblTransport transport = _transportFactory(port);

        transport.LineReceived += OnTransportLineReceived;
        transport.ErrorOccurred += OnTransportError;

        _transport = transport;
        _lastStreamError = null;
        await transport.ConnectAsync(port, baudRate, _options, ct).ConfigureAwait(false);

        CurrentStatus = CurrentStatus with { State = GrblState.Idle };
        StatusUpdated?.Invoke(CurrentStatus);
        Log(LogDirection.System, $"Connected to {port} @ {baudRate} baud ({_options.StreamingMode}, RX {_options.RxBufferSizeBytes} B).");

        _poller.Configure(_options.StatusPollIntervalMs);
    }

    public void UpdateOptions(GrblConnectionOptions options)
    {
        _options = NormalizeOptions(options);
        if (IsConnected && !_disposed)
        {
            _poller.Configure(_options.StatusPollIntervalMs);
        }
    }

    public async Task DisconnectAsync()
    {
        await CancelActiveJobAsync().ConfigureAwait(false);
        await _poller.StopAsync().ConfigureAwait(false);

        if (_transport != null)
        {
            _transport.LineReceived -= OnTransportLineReceived;
            _transport.ErrorOccurred -= OnTransportError;
            await _transport.DisconnectAsync().ConfigureAwait(false);
            _transport.Dispose();
            _transport = null;
        }

        lock (_streamLock)
        {
            _streamer.ResetLocked();
            _idleWaiter.ResetLocked();
        }

        CurrentStatus = new GrblStatus(GrblState.Disconnected, default, default, default, 0, 0);
        StatusUpdated?.Invoke(CurrentStatus);
        Log(LogDirection.System, "Disconnected.");
    }

    public async Task SendRawCommandAsync(string cmd, CancellationToken ct = default)
    {
        if (_transport is not { IsConnected: true }) return;
        string trimmed = cmd.Trim();
        if (string.IsNullOrEmpty(trimmed)) return;
        if (trimmed.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0)
        {
            throw new ArgumentException("GRBL command must be a single line without embedded line breaks.", nameof(cmd));
        }
        Log(LogDirection.Tx, trimmed);
        await _transport.SendLineAsync(trimmed, ct).ConfigureAwait(false);
    }

    public Task JogAsync(double dxMm, double dyMm, double feedMmPerMin, CancellationToken ct = default) =>
        SendRawCommandAsync(
            string.Format(CultureInfo.InvariantCulture, "$J=G91 X{0:0.###} Y{1:0.###} F{2:0}", dxMm, dyMm, Math.Max(10, feedMmPerMin)),
            ct);

    public Task HomeAsync(CancellationToken ct = default) => SendRawCommandAsync("$H", ct);
    public Task HomeAndWaitAsync(CancellationToken ct = default) =>
        StreamJobInternalAsync(["$H"], progress: null, minAckTimeoutSeconds: 60, externalCt: ct);
    public Task UnlockAsync(CancellationToken ct = default) => SendRawCommandAsync("$X", ct);
    public Task SetOriginAsync(CancellationToken ct = default) => SendRawCommandAsync("G10 L20 P1 X0 Y0", ct);
    public Task GoToOriginAsync(CancellationToken ct = default) => SendRawCommandAsync("G90 G0 X0 Y0", ct);
    public Task SendAirAssistMistOnAsync(CancellationToken ct = default) => SendRawCommandAsync("M7", ct);
    public Task SendAirAssistFloodOnAsync(CancellationToken ct = default) => SendRawCommandAsync("M8", ct);
    public Task SendAirAssistOffAsync(CancellationToken ct = default) => SendRawCommandAsync("M9", ct);

    public async Task SetFireLaserAsync(bool enable, double powerPercent, MachineProfile profile, CancellationToken ct = default)
    {
        if (!enable)
        {
            await SendRawCommandAsync("M5", ct).ConfigureAwait(false);
            return;
        }

        ArgumentNullException.ThrowIfNull(profile);
        int maxS = MachineProfileLimits.ClampMaxSValue(profile.MaxSValue);
        double clampedPower = MachineProfileLimits.ClampFirePowerPercent(powerPercent);
        int s = Math.Clamp((int)Math.Round(clampedPower / 100.0 * maxS), 1, maxS);
        await SendRawCommandAsync($"M3 S{s}", ct).ConfigureAwait(false);
    }

    public Task RunFrameAsync(IEnumerable<string> frameGcode, CancellationToken ct = default) =>
        StreamJobAsync([.. frameGcode], progress: null, ct);

    public void PauseJob()
    {
        _transport?.SendRealtimeByte((byte)'!');
        Log(LogDirection.System, "Feed Hold (!) sent.");
    }

    public void ResumeJob()
    {
        _transport?.SendRealtimeByte((byte)'~');
        Log(LogDirection.System, "Cycle Start (~) sent.");
    }

    public async Task EmergencyStopAsync()
    {
        Log(LogDirection.System, "EMERGENCY STOP (Soft Reset 0x18 + M5 + M9).");
        await CancelActiveJobAsync().ConfigureAwait(false);

        lock (_streamLock)
        {
            _streamer.ResetLocked();
            _idleWaiter.ResetLocked();
        }

        var transport = _transport;
        if (transport != null)
        {
            try { await transport.SendEmergencyStopAsync().ConfigureAwait(false); }
            catch (Exception ex) { OnTransportError($"Emergency stop failed: {ex.Message}"); }
        }

        await Task.Delay(60).ConfigureAwait(false);
        if (_transport is { IsConnected: true })
        {
            try { await _transport.SendLineAsync("M5").ConfigureAwait(false); } catch { }
            try { await _transport.SendLineAsync("M9").ConfigureAwait(false); } catch { }
        }
    }

    public Task StreamJobAsync(
        IReadOnlyList<string> rawLines,
        IProgress<JobProgress>? progress = null,
        CancellationToken externalCt = default)
        => StreamJobInternalAsync(rawLines, progress, minAckTimeoutSeconds: 0, externalCt);

    public Task WaitForIdleAsync(CancellationToken ct = default)
        => WaitForIdleInternalAsync(initialStatusTimeout: null, externalCt: ct);

    internal async Task WaitForIdleInternalAsync(TimeSpan? initialStatusTimeout, CancellationToken externalCt = default)
    {
        var transport = _transport ?? throw new InvalidOperationException("Not connected to GRBL.");
        if (!transport.IsConnected) throw new InvalidOperationException("Serial connection is no longer active. Please reconnect.");
        if (_streamer.IsStreaming) throw new InvalidOperationException("Cannot wait for idle while a job is still streaming.");
        if (_idleWaiter.IsWaitingForIdle) throw new InvalidOperationException("Already waiting for GRBL to become idle.");

        var opts = _options;
        if (opts.StatusPollIntervalMs <= 0) return;

        TimeSpan probeTimeout = initialStatusTimeout
            ?? TimeSpan.FromMilliseconds(Math.Max(2_000, opts.StatusPollIntervalMs * 4));

        _jobCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        using CancellationTokenRegistration cancelReg = _jobCts.Token.UnsafeRegister(
            static state => ((GrblController)state!).SignalStreamWakeup(),
            this);
        try
        {
            await _idleWaiter.WaitForIdleAsync(probeTimeout, _jobCts.Token).ConfigureAwait(false);
        }
        finally
        {
            _jobCts?.Dispose();
            _jobCts = null;
        }
    }

    internal static string StripComments(string raw) => GrblProtocolLineRouter.StripComments(raw);

    private async Task StreamJobInternalAsync(
        IReadOnlyList<string> rawLines,
        IProgress<JobProgress>? progress,
        int minAckTimeoutSeconds,
        CancellationToken externalCt)
    {
        var transport = _transport ?? throw new InvalidOperationException("Not connected to GRBL.");
        if (!transport.IsConnected) throw new InvalidOperationException("Serial connection is no longer active. Please reconnect.");
        if (_streamer.IsStreaming) throw new InvalidOperationException("Another job is already streaming.");

        _jobCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        using CancellationTokenRegistration cancelReg = _jobCts.Token.UnsafeRegister(
            static state => ((GrblController)state!).SignalStreamWakeup(),
            this);
        try
        {
            await _streamer.StreamAsync(
                transport,
                rawLines,
                _options,
                progress,
                minAckTimeoutSeconds,
                _jobCts.Token,
                () => _lastStreamError = null).ConfigureAwait(false);
        }
        finally
        {
            _jobCts?.Dispose();
            _jobCts = null;
        }
    }

    private async Task CancelActiveJobAsync()
    {
        var jobCts = _jobCts;
        if (jobCts != null)
        {
            try { await jobCts.CancelAsync().ConfigureAwait(false); }
            catch (ObjectDisposedException) { }
        }
    }

    private static GrblConnectionOptions NormalizeOptions(GrblConnectionOptions options) => options with
    {
        RxBufferSizeBytes = MachineProfileLimits.ClampRxBufferSizeBytes(options.RxBufferSizeBytes),
        StatusPollIntervalMs = MachineProfileLimits.ClampStatusPollIntervalMs(options.StatusPollIntervalMs),
        CommandAckTimeoutSeconds = MachineProfileLimits.ClampCommandAckTimeoutSeconds(options.CommandAckTimeoutSeconds)
    };

    private void OnTransportLineReceived(string line) => _lineRouter.RouteLine(line);

    private void OnUnexpectedReset(string message)
    {
        _lastStreamError = message;
        SignalStreamWakeup();
        AlarmOrErrorReceived?.Invoke(message);
        Log(LogDirection.System, message);
    }

    private void OnProtocolErrorOrAlarm(string described)
    {
        _lastStreamError = described;
        ReleaseOnePendingLine();
        AlarmOrErrorReceived?.Invoke(described);
        Log(LogDirection.System, described);
    }

    private void UpdateStatus(GrblStatus status, bool fromTransport = false)
    {
        lock (_streamLock)
        {
            CurrentStatus = status;
            if (status.State is GrblState.Hold or GrblState.Door)
            {
                _streamer.RefreshClockForHoldLocked();
            }
            _idleWaiter.OnStatusUpdatedLocked(fromTransport);
        }
        StatusUpdated?.Invoke(status);
    }

    private void ReleaseOnePendingLine()
    {
        lock (_streamLock)
        {
            _streamer.ReleaseOnePendingLineLocked();
            _idleWaiter.SignalLocked();
        }
    }

    private void SignalStreamWakeup()
    {
        lock (_streamLock)
        {
            _streamer.SignalLocked();
            _idleWaiter.SignalLocked();
        }
    }

    private void OnTransportError(string msg)
    {
        _lastStreamError = msg;
        SignalStreamWakeup();
        Log(LogDirection.System, msg);
        AlarmOrErrorReceived?.Invoke(msg);
    }

    private void Log(LogDirection dir, string text) =>
        LogAdded?.Invoke(new GrblLogEntry(DateTime.Now, dir, text));

    public void Dispose()
    {
        _disposed = true;
        _poller.Dispose();
        _jobCts?.Cancel();
        _jobCts?.Dispose();
        _transport?.Dispose();
        _transport = null;
    }
}
