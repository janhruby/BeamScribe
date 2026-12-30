using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Grbl;

public sealed class GrblController : IDisposable
{
    public const int MaxRxBufferBytes = 127;

    private readonly GrblStatusParser _statusParser = new();
    private readonly Lock _streamLock = new();
    private readonly Queue<int> _pendingLineBytes = new();
    private readonly SingleWaiterSignal _ackWaiter = new();
    private readonly SingleWaiterSignal _statusWaiter = new();
    private readonly Func<string, IGrblTransport> _transportFactory;
    private readonly TimeProvider _timeProvider;

    private IGrblTransport? _transport;
    private ITimer? _pollTimer;
    private int _pollInFlight;
    private GrblConnectionOptions _options = new();
    private int _rxBufferUsed;
    private long _lastAckProgressTimestamp;
    private int _activeAckTimeoutSeconds;
    private bool _ackTimedOut;
    private long _statusVersion;
    private bool _idleProbeTimedOut;
    private CancellationTokenSource? _jobCts;
    private volatile string? _lastStreamError;
    private volatile bool _isStreaming;
    private volatile bool _isWaitingForIdle;
    private volatile bool _disposed;

    public bool IsConnected => _transport is { IsConnected: true };
    public bool IsStreaming => _isStreaming;
    public int CurrentRxBufferBytes { get { lock (_streamLock) return _rxBufferUsed; } }
    public int PeakRxBufferBytes { get; private set; }
    public int PeakInFlightLines { get; private set; }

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

        ConfigurePollTimer();
    }

    public void UpdateOptions(GrblConnectionOptions options)
    {
        _options = NormalizeOptions(options);
        if (IsConnected && !_disposed)
        {
            ConfigurePollTimer();
        }
    }

    private void ConfigurePollTimer()
    {
        var previousTimer = Interlocked.Exchange(ref _pollTimer, null);
        previousTimer?.Dispose();

        if (_disposed || _options.StatusPollIntervalMs <= 0)
        {
            return;
        }

        TimeSpan interval = TimeSpan.FromMilliseconds(_options.StatusPollIntervalMs);
        _pollTimer = _timeProvider.CreateTimer(
            static state => ((GrblController)state!).OnPollTimerTick(),
            this,
            dueTime: interval,
            period: interval);
    }

    private void OnPollTimerTick()
    {
        if (_disposed) return;
        if (_isStreaming && !_options.PollStatusDuringJob) return;
        SendStatusPollNow();
    }

    private void SendStatusPollNow()
    {
        if (_disposed) return;
        var t = _transport;
        if (t is not { IsConnected: true }) return;
        if (Interlocked.CompareExchange(ref _pollInFlight, 1, 0) != 0) return;
        try
        {
            t.SendRealtimeByte((byte)'?');
        }
        catch
        {
        }
        finally
        {
            Interlocked.Exchange(ref _pollInFlight, 0);
        }
    }

    private static GrblConnectionOptions NormalizeOptions(GrblConnectionOptions options) => options with
    {
        RxBufferSizeBytes = MachineProfileLimits.ClampRxBufferSizeBytes(options.RxBufferSizeBytes),
        StatusPollIntervalMs = MachineProfileLimits.ClampStatusPollIntervalMs(options.StatusPollIntervalMs),
        CommandAckTimeoutSeconds = MachineProfileLimits.ClampCommandAckTimeoutSeconds(options.CommandAckTimeoutSeconds)
    };

    public async Task DisconnectAsync()
    {
        var jobCts = _jobCts;
        if (jobCts != null)
        {
            try
            {
                await jobCts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
            }
        }

        var pollTimer = Interlocked.Exchange(ref _pollTimer, null);
        if (pollTimer != null)
        {
            await pollTimer.DisposeAsync().ConfigureAwait(false);
        }

        Interlocked.Exchange(ref _pollInFlight, 0);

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
            _pendingLineBytes.Clear();
            _rxBufferUsed = 0;
            _ackTimedOut = false;
            _idleProbeTimedOut = false;
            _ackWaiter.Signal();
            _statusWaiter.Signal();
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

    public Task JogAsync(double dxMm, double dyMm, double feedMmPerMin, CancellationToken ct = default)
    {
        string cmd = string.Format(
            CultureInfo.InvariantCulture,
            "$J=G91 X{0:0.###} Y{1:0.###} F{2:0}",
            dxMm, dyMm, Math.Max(10, feedMmPerMin));
        return SendRawCommandAsync(cmd, ct);
    }

    public Task HomeAsync(CancellationToken ct = default) => SendRawCommandAsync("$H", ct);
    public Task HomeAndWaitAsync(CancellationToken ct = default)
        => StreamJobInternalAsync(new[] { "$H" }, progress: null, minAckTimeoutSeconds: 60, externalCt: ct);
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

    public Task RunFrameAsync(IEnumerable<string> frameGcode, CancellationToken ct = default)
    {
        var list = new List<string>(frameGcode);
        return StreamJobAsync(list, progress: null, ct);
    }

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
        var jobCts = _jobCts;
        if (jobCts != null)
        {
            try
            {
                await jobCts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
            }
        }
        lock (_streamLock)
        {
            _pendingLineBytes.Clear();
            _rxBufferUsed = 0;
            _ackTimedOut = false;
            _idleProbeTimedOut = false;
            _ackWaiter.Signal();
            _statusWaiter.Signal();
        }

        var transport = _transport;
        if (transport != null)
        {
            try
            {
                await transport.SendEmergencyStopAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                OnTransportError($"Emergency stop failed: {ex.Message}");
            }
        }

        await Task.Delay(60).ConfigureAwait(false);
        if (_transport is { IsConnected: true })
        {
            try { await _transport.SendLineAsync("M5").ConfigureAwait(false); } catch { }
            try { await _transport.SendLineAsync("M9").ConfigureAwait(false); } catch { }
        }
    }

    /// <summary>
    /// Streams G-code lines using either Synchronous (ok-per-line) or Buffered character-counting protocol.
    /// </summary>
    public Task StreamJobAsync(
        IReadOnlyList<string> rawLines,
        IProgress<JobProgress>? progress = null,
        CancellationToken externalCt = default)
        => StreamJobInternalAsync(rawLines, progress, minAckTimeoutSeconds: 0, externalCt);

    private async Task StreamJobInternalAsync(
        IReadOnlyList<string> rawLines,
        IProgress<JobProgress>? progress,
        int minAckTimeoutSeconds,
        CancellationToken externalCt)
    {
        var transport = _transport ?? throw new InvalidOperationException("Not connected to GRBL.");
        if (!transport.IsConnected)
        {
            throw new InvalidOperationException("Serial connection is no longer active. Please reconnect.");
        }
        if (_isStreaming) throw new InvalidOperationException("Another job is already streaming.");

        // Filter comments/empty lines
        var lines = new List<string>(rawLines.Count);
        foreach (var raw in rawLines)
        {
            string trimmedRaw = raw.Trim();
            if (trimmedRaw.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0)
            {
                throw new ArgumentException("G-code line cannot contain embedded line breaks.", nameof(rawLines));
            }
            string cleaned = StripComments(trimmedRaw);
            if (!string.IsNullOrEmpty(cleaned))
            {
                lines.Add(cleaned);
            }
        }

        if (lines.Count == 0) return;

        var opts = _options;
        int eolBytes = opts.UseCrLfLineEndings ? 2 : 1;
        int rxLimit = opts.StreamingMode == GrblStreamingMode.Buffered
            ? Math.Clamp(opts.RxBufferSizeBytes, 32, MaxRxBufferBytes)
            : MaxRxBufferBytes;
        int ackTimeoutSeconds = opts.CommandAckTimeoutSeconds <= 0
            ? 0
            : Math.Max(opts.CommandAckTimeoutSeconds, minAckTimeoutSeconds);

        _jobCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        var ct = _jobCts.Token;
        _isStreaming = true;
        _lastStreamError = null;
        PeakRxBufferBytes = 0;
        PeakInFlightLines = 0;

        lock (_streamLock)
        {
            _pendingLineBytes.Clear();
            _rxBufferUsed = 0;
            _activeAckTimeoutSeconds = ackTimeoutSeconds;
            _lastAckProgressTimestamp = _timeProvider.GetTimestamp();
            _ackTimedOut = false;
            _ackWaiter.Reset();
        }

        using CancellationTokenRegistration cancelReg = ct.UnsafeRegister(
            static state => ((GrblController)state!).SignalStreamWakeup(),
            this);

        using ITimer? watchdogTimer = ackTimeoutSeconds > 0
            ? _timeProvider.CreateTimer(
                static state => ((GrblController)state!).OnAckWatchdogTick(),
                this,
                TimeSpan.FromSeconds(1),
                TimeSpan.FromSeconds(1))
            : null;

        int total = lines.Count;
        int sentCount = 0;

        try
        {
            foreach (var line in lines)
            {
                ct.ThrowIfCancellationRequested();
                if (_lastStreamError != null)
                {
                    throw new InvalidOperationException(_lastStreamError);
                }

                int byteLen = Encoding.ASCII.GetByteCount(line) + eolBytes;
                if (byteLen > rxLimit)
                {
                    throw new InvalidOperationException(
                        $"G-code line ({byteLen} bytes) exceeds configured RX buffer ({rxLimit} bytes): {line}");
                }

                if (opts.StreamingMode == GrblStreamingMode.Buffered)
                {
                    await WaitForAckConditionAsync(
                        waitForDrain: false,
                        byteLen: byteLen,
                        rxLimit: rxLimit,
                        timeoutSeconds: ackTimeoutSeconds,
                        mode: opts.StreamingMode,
                        ct: ct).ConfigureAwait(false);
                }

                lock (_streamLock)
                {
                    _pendingLineBytes.Enqueue(byteLen);
                    _rxBufferUsed += byteLen;
                    if (_rxBufferUsed > PeakRxBufferBytes) PeakRxBufferBytes = _rxBufferUsed;
                    if (_pendingLineBytes.Count > PeakInFlightLines) PeakInFlightLines = _pendingLineBytes.Count;
                }

                Log(LogDirection.Tx, line);
                await transport.SendLineAsync(line, ct).ConfigureAwait(false);
                sentCount++;
                progress?.Report(new JobProgress(sentCount, total, sentCount * 100.0 / total));

                if (opts.StreamingMode == GrblStreamingMode.Synchronous)
                {
                    await WaitForAckConditionAsync(
                        waitForDrain: true,
                        byteLen: 0,
                        rxLimit: rxLimit,
                        timeoutSeconds: ackTimeoutSeconds,
                        mode: opts.StreamingMode,
                        ct: ct).ConfigureAwait(false);
                }
            }

            // Wait for remaining queued lines to be acknowledged
            await WaitForAckConditionAsync(
                waitForDrain: true,
                byteLen: 0,
                rxLimit: rxLimit,
                timeoutSeconds: ackTimeoutSeconds,
                mode: opts.StreamingMode,
                ct: ct).ConfigureAwait(false);

            progress?.Report(new JobProgress(total, total, 100.0));
        }
        finally
        {
            _isStreaming = false;
            lock (_streamLock)
            {
                _activeAckTimeoutSeconds = 0;
                _ackTimedOut = false;
            }
            _jobCts?.Dispose();
            _jobCts = null;
        }
    }

    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder))]
    private async ValueTask WaitForAckConditionAsync(
        bool waitForDrain,
        int byteLen,
        int rxLimit,
        int timeoutSeconds,
        GrblStreamingMode mode,
        CancellationToken ct)
    {
        bool resetClock = true;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (_lastStreamError != null)
            {
                throw new InvalidOperationException(_lastStreamError);
            }

            ValueTask<bool> waitTask;
            bool timedOut = false;
            lock (_streamLock)
            {
                bool satisfied = waitForDrain
                    ? _pendingLineBytes.Count == 0
                    : _rxBufferUsed + byteLen <= rxLimit;
                if (satisfied)
                {
                    return;
                }

                if (resetClock || CurrentStatus.State is GrblState.Hold or GrblState.Door)
                {
                    _lastAckProgressTimestamp = _timeProvider.GetTimestamp();
                    _ackTimedOut = false;
                    resetClock = false;
                }
                else if (timeoutSeconds > 0 && _ackTimedOut)
                {
                    timedOut = true;
                }

                waitTask = timedOut ? default : _ackWaiter.WaitAsync();
            }

            if (timedOut)
            {
                await HandleAckTimeoutAsync(timeoutSeconds, mode).ConfigureAwait(false);
            }

            await waitTask.ConfigureAwait(false);
        }
    }

    private async Task HandleAckTimeoutAsync(int timeoutSeconds, GrblStreamingMode mode)
    {
        if (_transport is { IsConnected: true })
        {
            try { await _transport.SendLineAsync("M5", CancellationToken.None).ConfigureAwait(false); } catch { }
        }

        throw new TimeoutException(
            $"Timed out after {timeoutSeconds}s waiting for GRBL 'ok' response ({mode} mode). Try Synchronous mode or check the serial connection.");
    }

    private void OnAckWatchdogTick()
    {
        if (_disposed || !_isStreaming) return;

        if (CurrentStatus.State is GrblState.Hold or GrblState.Door)
        {
            lock (_streamLock)
            {
                _lastAckProgressTimestamp = _timeProvider.GetTimestamp();
                _ackTimedOut = false;
            }
            return;
        }

        lock (_streamLock)
        {
            int timeoutSeconds = _activeAckTimeoutSeconds;
            if (timeoutSeconds <= 0 || _pendingLineBytes.Count == 0)
            {
                _lastAckProgressTimestamp = _timeProvider.GetTimestamp();
                _ackTimedOut = false;
                return;
            }

            if (_timeProvider.GetElapsedTime(_lastAckProgressTimestamp).TotalSeconds >= timeoutSeconds)
            {
                _ackTimedOut = true;
                _ackWaiter.Signal();
            }
        }
    }

    /// <summary>
    /// Polls GRBL status ('?') after G-code streaming completes until the controller reports Idle
    /// (all buffered motion and dwells finished). Returns immediately when status polling is disabled
    /// (<see cref="GrblConnectionOptions.StatusPollIntervalMs"/> &lt;= 0).
    /// </summary>
    public Task WaitForIdleAsync(CancellationToken ct = default)
        => WaitForIdleInternalAsync(initialStatusTimeout: null, externalCt: ct);

    internal async Task WaitForIdleInternalAsync(TimeSpan? initialStatusTimeout, CancellationToken externalCt = default)
    {
        var transport = _transport ?? throw new InvalidOperationException("Not connected to GRBL.");
        if (!transport.IsConnected)
        {
            throw new InvalidOperationException("Serial connection is no longer active. Please reconnect.");
        }
        if (_isStreaming)
        {
            throw new InvalidOperationException("Cannot wait for idle while a job is still streaming.");
        }
        if (_isWaitingForIdle)
        {
            throw new InvalidOperationException("Already waiting for GRBL to become idle.");
        }

        var opts = _options;
        if (opts.StatusPollIntervalMs <= 0)
        {
            return;
        }

        TimeSpan probeTimeout = initialStatusTimeout
            ?? TimeSpan.FromMilliseconds(Math.Max(2_000, opts.StatusPollIntervalMs * 4));

        _jobCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        var ct = _jobCts.Token;

        long lastSeenVersion;
        lock (_streamLock)
        {
            lastSeenVersion = _statusVersion;
            _idleProbeTimedOut = false;
            _statusWaiter.Reset();
        }

        _isWaitingForIdle = true;
        bool receivedFreshStatus = false;
        bool probeTimerDisabled = false;
        bool sawBusyState = false;
        int consecutiveIdleCount = 0;

        using CancellationTokenRegistration cancelReg = ct.UnsafeRegister(
            static state => ((GrblController)state!).SignalStreamWakeup(),
            this);

        using ITimer probeTimer = _timeProvider.CreateTimer(
            static state => ((GrblController)state!).OnIdleProbeTimeout(),
            this,
            dueTime: probeTimeout,
            period: Timeout.InfiniteTimeSpan);

        try
        {
            // Send an immediate '?' so completion is detected without waiting a full poll interval.
            SendStatusPollNow();

            while (true)
            {
                ValueTask<bool> waitTask = default;
                bool sendConfirmingPoll = false;
                bool timedOutWithoutStatus = false;
                bool disableProbeTimerNow = false;
                string? terminalError = null;

                lock (_streamLock)
                {
                    ct.ThrowIfCancellationRequested();

                    if (_lastStreamError != null)
                    {
                        terminalError = _lastStreamError;
                    }
                    else if (_transport is not { IsConnected: true })
                    {
                        terminalError = "Serial connection lost while waiting for machine to finish.";
                    }
                    else if (_statusVersion > lastSeenVersion)
                    {
                        lastSeenVersion = _statusVersion;
                        receivedFreshStatus = true;
                        if (!probeTimerDisabled)
                        {
                            probeTimerDisabled = true;
                            disableProbeTimerNow = true;
                        }

                        switch (CurrentStatus.State)
                        {
                            case GrblState.Idle:
                            case GrblState.Check:
                                if (sawBusyState || ++consecutiveIdleCount >= 2)
                                {
                                    return;
                                }

                                // Request one confirming '?' to rule out a stale in-flight Idle from before streaming finished.
                                sendConfirmingPoll = true;
                                break;

                            case GrblState.Alarm:
                                terminalError = "GRBL entered Alarm state before job motion completed.";
                                break;

                            case GrblState.Disconnected:
                                terminalError = "Serial connection lost while waiting for machine to finish.";
                                break;

                            default:
                                sawBusyState = true;
                                consecutiveIdleCount = 0;
                                break;
                        }
                    }
                    else if (!receivedFreshStatus && _idleProbeTimedOut)
                    {
                        timedOutWithoutStatus = true;
                    }

                    if (terminalError == null && !timedOutWithoutStatus)
                    {
                        waitTask = _statusWaiter.WaitAsync();
                    }
                }

                if (disableProbeTimerNow)
                {
                    probeTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                }

                if (terminalError != null)
                {
                    throw new InvalidOperationException(terminalError);
                }

                if (timedOutWithoutStatus)
                {
                    Log(LogDirection.System, "No GRBL status response received while waiting for machine idle; continuing.");
                    return;
                }

                if (sendConfirmingPoll)
                {
                    SendStatusPollNow();
                }

                await waitTask.ConfigureAwait(false);
            }
        }
        finally
        {
            _isWaitingForIdle = false;
            lock (_streamLock)
            {
                _idleProbeTimedOut = false;
            }
            _jobCts?.Dispose();
            _jobCts = null;
        }
    }

    private void OnIdleProbeTimeout()
    {
        if (_disposed || !_isWaitingForIdle) return;
        lock (_streamLock)
        {
            _idleProbeTimedOut = true;
            _statusWaiter.Signal();
        }
    }

    private void OnTransportLineReceived(string line)
    {
        string trimmed = line.Trim();
        if (string.IsNullOrEmpty(trimmed)) return;

        if (_statusParser.TryParse(trimmed, out var status))
        {
            UpdateStatus(status, fromTransport: true);
            return;
        }

        if (trimmed.StartsWith('<'))
        {
            int end = trimmed.IndexOf('>');
            if (end > 0 && _statusParser.TryParse(trimmed[..(end + 1)], out var splitStatus))
            {
                UpdateStatus(splitStatus, fromTransport: true);
                string rest = trimmed[(end + 1)..].Trim();
                if (string.IsNullOrEmpty(rest)) return;
                trimmed = rest;
            }
        }
        else if (trimmed.StartsWith("ok", StringComparison.OrdinalIgnoreCase))
        {
            int angle = trimmed.IndexOf('<');
            if (angle >= 2 && trimmed[..angle].Trim().Equals("ok", StringComparison.OrdinalIgnoreCase))
            {
                Log(LogDirection.Rx, "ok");
                ReleaseOnePendingLine();
                string rest = trimmed[angle..].Trim();
                if (_statusParser.TryParse(rest, out var trailingStatus))
                {
                    UpdateStatus(trailingStatus, fromTransport: true);
                }
                return;
            }
        }

        Log(LogDirection.Rx, trimmed);

        if (trimmed.Equals("ok", StringComparison.OrdinalIgnoreCase))
        {
            ReleaseOnePendingLine();
            return;
        }

        if ((_isStreaming || _isWaitingForIdle) && trimmed.StartsWith("Grbl ", StringComparison.OrdinalIgnoreCase))
        {
            _lastStreamError = $"Controller reset unexpectedly during job ({trimmed}).";
            SignalStreamWakeup();
            AlarmOrErrorReceived?.Invoke(_lastStreamError);
            Log(LogDirection.System, _lastStreamError);
            return;
        }

        if (trimmed.StartsWith("error:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("ALARM:", StringComparison.OrdinalIgnoreCase))
        {
            string described = GrblErrorCatalog.Describe(trimmed);
            _lastStreamError = described;
            ReleaseOnePendingLine();
            AlarmOrErrorReceived?.Invoke(described);
            Log(LogDirection.System, described);
        }
    }

    private void UpdateStatus(GrblStatus status, bool fromTransport = false)
    {
        lock (_streamLock)
        {
            CurrentStatus = status;
            if (fromTransport)
            {
                _statusVersion++;
            }
            if (_isStreaming && status.State is GrblState.Hold or GrblState.Door)
            {
                _lastAckProgressTimestamp = _timeProvider.GetTimestamp();
                _ackTimedOut = false;
            }
            _statusWaiter.Signal();
        }
        StatusUpdated?.Invoke(status);
    }

    private void ReleaseOnePendingLine()
    {
        lock (_streamLock)
        {
            if (_pendingLineBytes.Count > 0)
            {
                int freed = _pendingLineBytes.Dequeue();
                _rxBufferUsed = Math.Max(0, _rxBufferUsed - freed);
            }
            _lastAckProgressTimestamp = _timeProvider.GetTimestamp();
            _ackTimedOut = false;
            _ackWaiter.Signal();
            _statusWaiter.Signal();
        }
    }

    private void SignalStreamWakeup()
    {
        lock (_streamLock)
        {
            _ackWaiter.Signal();
            _statusWaiter.Signal();
        }
    }

    private void OnTransportError(string msg)
    {
        _lastStreamError = msg;
        SignalStreamWakeup();
        Log(LogDirection.System, msg);
        AlarmOrErrorReceived?.Invoke(msg);
    }

    internal static string StripComments(string raw)
    {
        string s = raw.Trim();
        int semi = s.IndexOf(';');
        if (semi >= 0) s = s[..semi].Trim();
        while (true)
        {
            int p1 = s.IndexOf('(');
            if (p1 < 0) break;
            int p2 = s.IndexOf(')', p1);
            if (p2 < 0) break;
            s = (s[..p1] + s[(p2 + 1)..]).Trim();
        }
        return s;
    }

    private void Log(LogDirection dir, string text)
    {
        LogAdded?.Invoke(new GrblLogEntry(DateTime.Now, dir, text));
    }

    public void Dispose()
    {
        _disposed = true;
        Interlocked.Exchange(ref _pollTimer, null)?.Dispose();
        Interlocked.Exchange(ref _pollInFlight, 0);
        _jobCts?.Cancel();
        _jobCts?.Dispose();
        _transport?.Dispose();
        _transport = null;
    }
}
