using System.Diagnostics;
using System.Globalization;
using System.Text;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Grbl;

public sealed class GrblController : IDisposable
{
    public const int MaxRxBufferBytes = 127;

    private readonly GrblStatusParser _statusParser = new();
    private readonly Lock _streamLock = new();
    private readonly Queue<int> _pendingLineBytes = new();
    private readonly Func<string, IGrblTransport> _transportFactory;

    private IGrblTransport? _transport;
    private Timer? _pollTimer;
    private int _pollInFlight;
    private GrblConnectionOptions _options = new();
    private int _rxBufferUsed;
    private TaskCompletionSource<bool>? _ackSignal;
    private CancellationTokenSource? _jobCts;
    private string? _lastStreamError;
    private volatile bool _isStreaming;
    private volatile bool _disposed;

    public bool IsConnected => _transport is { IsConnected: true };
    public bool IsStreaming => _isStreaming;
    public GrblConnectionOptions ActiveOptions => _options;
    public int CurrentRxBufferBytes { get { lock (_streamLock) return _rxBufferUsed; } }
    public int PeakRxBufferBytes { get; private set; }
    public int PeakInFlightLines { get; private set; }

    public GrblStatus CurrentStatus { get; private set; } = new(
        GrblState.Disconnected, default, default, default, 0, 0);

    public event Action<GrblStatus>? StatusUpdated;
    public event Action<GrblLogEntry>? LogAdded;
    public event Action<string>? AlarmOrErrorReceived;

    public GrblController(double simSpeedMultiplier = 1.0, Func<string, IGrblTransport>? transportFactory = null)
    {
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
        _pollTimer?.Dispose();
        _pollTimer = null;

        if (_disposed || _options.StatusPollIntervalMs <= 0)
        {
            return;
        }

        int interval = _options.StatusPollIntervalMs;
        _pollTimer = new Timer(_ =>
        {
            if (_disposed) return;
            if (_isStreaming && !_options.PollStatusDuringJob) return;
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
        }, null, dueTime: interval, period: interval);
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
            _ackSignal?.TrySetCanceled();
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

    public void CancelJog()
    {
        _transport?.SendRealtimeByte(0x85);
    }

    public Task HomeAsync(CancellationToken ct = default) => SendRawCommandAsync("$H", ct);
    public Task HomeAndWaitAsync(CancellationToken ct = default)
        => StreamJobInternalAsync(new[] { "$H" }, progress: null, minAckTimeoutSeconds: 60, externalCt: ct);
    public Task UnlockAsync(CancellationToken ct = default) => SendRawCommandAsync("$X", ct);
    public Task SetOriginAsync(CancellationToken ct = default) => SendRawCommandAsync("G10 L20 P1 X0 Y0", ct);
    public Task GoToOriginAsync(CancellationToken ct = default) => SendRawCommandAsync("G90 G0 X0 Y0", ct);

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
        Log(LogDirection.System, "EMERGENCY STOP (Soft Reset 0x18 + M5).");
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
            _ackSignal?.TrySetCanceled();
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
            _ackSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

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
                    await WaitUntilAsync(
                        () => _rxBufferUsed + byteLen <= rxLimit,
                        ackTimeoutSeconds,
                        opts.StreamingMode,
                        ct).ConfigureAwait(false);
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
                    await WaitUntilAsync(
                        () => _pendingLineBytes.Count == 0,
                        ackTimeoutSeconds,
                        opts.StreamingMode,
                        ct).ConfigureAwait(false);
                }
            }

            // Wait for remaining queued lines to be acknowledged
            await WaitUntilAsync(
                () => _pendingLineBytes.Count == 0,
                ackTimeoutSeconds,
                opts.StreamingMode,
                ct).ConfigureAwait(false);

            progress?.Report(new JobProgress(total, total, 100.0));
        }
        finally
        {
            _isStreaming = false;
            _jobCts?.Dispose();
            _jobCts = null;
        }
    }

    private async Task WaitUntilAsync(
        Func<bool> condition,
        int timeoutSeconds,
        GrblStreamingMode mode,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (_lastStreamError != null)
            {
                throw new InvalidOperationException(_lastStreamError);
            }

            Task waitTask;
            lock (_streamLock)
            {
                if (condition()) return;
                waitTask = _ackSignal!.Task;
            }

            if (timeoutSeconds <= 0)
            {
                await waitTask.WaitAsync(ct).ConfigureAwait(false);
                continue;
            }

            if (CurrentStatus.State is GrblState.Hold or GrblState.Door)
            {
                sw.Restart();
            }

            int remainingMs = (int)Math.Max(1, timeoutSeconds * 1000L - sw.ElapsedMilliseconds);
            int sliceMs = Math.Min(1000, remainingMs);
            using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var delayTask = Task.Delay(sliceMs, delayCts.Token);
            var completed = await Task.WhenAny(waitTask, delayTask).ConfigureAwait(false);
            if (completed == waitTask)
            {
                delayCts.Cancel();
                await waitTask.ConfigureAwait(false);
                sw.Restart();
                continue;
            }

            ct.ThrowIfCancellationRequested();

            if (CurrentStatus.State is GrblState.Hold or GrblState.Door)
            {
                sw.Restart();
                continue;
            }

            if (sw.Elapsed.TotalSeconds >= timeoutSeconds)
            {
                if (_transport is { IsConnected: true })
                {
                    try { await _transport.SendLineAsync("M5", CancellationToken.None).ConfigureAwait(false); } catch { }
                }
                throw new TimeoutException(
                    $"Timed out after {timeoutSeconds}s waiting for GRBL 'ok' response ({mode} mode). Try Synchronous mode or check the serial connection.");
            }
        }
    }

    private void OnTransportLineReceived(string line)
    {
        string trimmed = line.Trim();
        if (string.IsNullOrEmpty(trimmed)) return;

        if (_statusParser.TryParse(trimmed, out var status))
        {
            CurrentStatus = status;
            StatusUpdated?.Invoke(status);
            return;
        }

        if (trimmed.StartsWith('<'))
        {
            int end = trimmed.IndexOf('>');
            if (end > 0 && _statusParser.TryParse(trimmed[..(end + 1)], out var splitStatus))
            {
                CurrentStatus = splitStatus;
                StatusUpdated?.Invoke(splitStatus);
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
                    CurrentStatus = trailingStatus;
                    StatusUpdated?.Invoke(trailingStatus);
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

        if (_isStreaming && trimmed.StartsWith("Grbl ", StringComparison.OrdinalIgnoreCase))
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

    private void ReleaseOnePendingLine()
    {
        lock (_streamLock)
        {
            if (_pendingLineBytes.Count > 0)
            {
                int freed = _pendingLineBytes.Dequeue();
                _rxBufferUsed = Math.Max(0, _rxBufferUsed - freed);
            }
            var old = _ackSignal;
            _ackSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            old?.TrySetResult(true);
        }
    }

    private void SignalStreamWakeup()
    {
        lock (_streamLock)
        {
            var old = _ackSignal;
            _ackSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            old?.TrySetResult(true);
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
        _pollTimer?.Dispose();
        _pollTimer = null;
        Interlocked.Exchange(ref _pollInFlight, 0);
        _jobCts?.Cancel();
        _jobCts?.Dispose();
        _transport?.Dispose();
        _transport = null;
    }
}
