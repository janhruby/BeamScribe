using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Grbl;

public sealed class GrblController : IDisposable
{
    public const int MaxRxBufferBytes = 127;

    private readonly GrblStatusParser _statusParser = new();
    private readonly object _streamLock = new();
    private readonly Queue<int> _pendingLineBytes = new();
    private readonly Func<string, IGrblTransport> _transportFactory;

    private IGrblTransport? _transport;
    private Timer? _pollTimer;
    private int _rxBufferUsed;
    private TaskCompletionSource<bool>? _ackSignal;
    private CancellationTokenSource? _jobCts;
    private string? _lastStreamError;
    private bool _isStreaming;
    private volatile bool _disposed;

    public bool IsConnected => _transport is { IsConnected: true };
    public bool IsStreaming => _isStreaming;
    public int CurrentRxBufferBytes { get { lock (_streamLock) return _rxBufferUsed; } }
    public int PeakRxBufferBytes { get; private set; }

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

    public async Task ConnectAsync(string port, int baudRate, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await DisconnectAsync().ConfigureAwait(false);

        IGrblTransport transport = _transportFactory(port);

        transport.LineReceived += OnTransportLineReceived;
        transport.ErrorOccurred += OnTransportError;

        _transport = transport;
        await transport.ConnectAsync(port, baudRate, ct).ConfigureAwait(false);

        CurrentStatus = CurrentStatus with { State = GrblState.Idle };
        StatusUpdated?.Invoke(CurrentStatus);
        Log(LogDirection.System, $"Connected to {port} @ {baudRate} baud.");

        _pollTimer = new Timer(_ =>
        {
            if (_disposed) return;
            var t = _transport;
            if (t is not { IsConnected: true }) return;
            try { t.SendRealtimeByte((byte)'?'); } catch { }
        }, null, dueTime: 200, period: 200);
    }

    public async Task DisconnectAsync()
    {
        _jobCts?.Cancel();
        _pollTimer?.Dispose();
        _pollTimer = null;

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

        int s = Math.Max(1, (int)Math.Round(Math.Clamp(powerPercent, 0.1, 20.0) / 100.0 * profile.MaxSValue));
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
        _jobCts?.Cancel();
        _transport?.SendRealtimeByte(0x18);
        lock (_streamLock)
        {
            _pendingLineBytes.Clear();
            _rxBufferUsed = 0;
            _ackSignal?.TrySetCanceled();
        }
        await Task.Delay(60).ConfigureAwait(false);
        if (_transport is { IsConnected: true })
        {
            try { await _transport.SendLineAsync("M5").ConfigureAwait(false); } catch { }
        }
    }

    /// <summary>
    /// Streams G-code lines using GRBL's 127-byte character-counting protocol.
    /// </summary>
    public async Task StreamJobAsync(
        IReadOnlyList<string> rawLines,
        IProgress<JobProgress>? progress = null,
        CancellationToken externalCt = default)
    {
        var transport = _transport ?? throw new InvalidOperationException("Not connected to GRBL.");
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

        _jobCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        var ct = _jobCts.Token;
        _isStreaming = true;
        _lastStreamError = null;
        PeakRxBufferBytes = 0;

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

                int byteLen = Encoding.ASCII.GetByteCount(line) + 1; // + '\n'
                if (byteLen > MaxRxBufferBytes)
                {
                    throw new InvalidOperationException($"G-code line exceeds 127-byte GRBL buffer: {line}");
                }

                // Wait until RX buffer has room for this line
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
                        if (_rxBufferUsed + byteLen <= MaxRxBufferBytes)
                        {
                            _pendingLineBytes.Enqueue(byteLen);
                            _rxBufferUsed += byteLen;
                            if (_rxBufferUsed > PeakRxBufferBytes) PeakRxBufferBytes = _rxBufferUsed;
                            break;
                        }
                        waitTask = _ackSignal!.Task;
                    }

                    await waitTask.WaitAsync(ct).ConfigureAwait(false);
                }

                Log(LogDirection.Tx, line);
                await transport.SendLineAsync(line, ct).ConfigureAwait(false);
                sentCount++;
                progress?.Report(new JobProgress(sentCount, total, sentCount * 100.0 / total));
            }

            // Wait for remaining queued lines to be acknowledged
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
                    if (_pendingLineBytes.Count == 0) break;
                    waitTask = _ackSignal!.Task;
                }
                await waitTask.WaitAsync(ct).ConfigureAwait(false);
            }

            progress?.Report(new JobProgress(total, total, 100.0));
        }
        finally
        {
            _isStreaming = false;
            _jobCts?.Dispose();
            _jobCts = null;
        }
    }

    private void OnTransportLineReceived(string line)
    {
        if (_statusParser.TryParse(line, out var status))
        {
            CurrentStatus = status;
            StatusUpdated?.Invoke(status);
            return;
        }

        Log(LogDirection.Rx, line);

        if (line.Equals("ok", StringComparison.OrdinalIgnoreCase))
        {
            ReleaseOnePendingLine();
            return;
        }

        if (line.StartsWith("error:", StringComparison.OrdinalIgnoreCase) ||
            line.StartsWith("ALARM:", StringComparison.OrdinalIgnoreCase))
        {
            string described = GrblErrorCatalog.Describe(line);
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

    private void OnTransportError(string msg)
    {
        _lastStreamError = msg;
        Log(LogDirection.System, msg);
        AlarmOrErrorReceived?.Invoke(msg);
    }

    private static string StripComments(string raw)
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
        _jobCts?.Cancel();
        _jobCts?.Dispose();
        _transport?.Dispose();
        _transport = null;
    }
}
