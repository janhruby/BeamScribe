using System.Runtime.CompilerServices;
using System.Text;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Grbl;

internal sealed class GrblJobStreamer(
    Lock streamLock,
    TimeProvider timeProvider,
    Func<GrblState> getState,
    Func<string?> getLastStreamError,
    Func<bool> isDisposed,
    Action<LogDirection, string> log)
{
    private readonly Queue<int> _pendingLineBytes = new();
    private readonly SingleWaiterSignal _ackWaiter = new();

    private int _rxBufferUsed;
    private long _lastAckProgressTimestamp;
    private int _activeAckTimeoutSeconds;
    private bool _ackTimedOut;
    private IGrblTransport? _activeTransport;
    private volatile bool _isStreaming;

    public bool IsStreaming => _isStreaming;
    public int CurrentRxBufferBytes { get { lock (streamLock) return _rxBufferUsed; } }
    public int PeakRxBufferBytes { get; private set; }
    public int PeakInFlightLines { get; private set; }

    public async Task StreamAsync(
        IGrblTransport transport,
        IReadOnlyList<string> rawLines,
        GrblConnectionOptions opts,
        IProgress<JobProgress>? progress,
        int minAckTimeoutSeconds,
        CancellationToken ct,
        Action clearLastStreamError)
    {
        var lines = new List<string>(rawLines.Count);
        foreach (var raw in rawLines)
        {
            string trimmedRaw = raw.Trim();
            if (trimmedRaw.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0)
            {
                throw new ArgumentException("G-code line cannot contain embedded line breaks.", nameof(rawLines));
            }
            string cleaned = GrblProtocolLineRouter.StripComments(trimmedRaw);
            if (!string.IsNullOrEmpty(cleaned)) lines.Add(cleaned);
        }

        if (lines.Count == 0) return;

        int eolBytes = opts.UseCrLfLineEndings ? 2 : 1;
        int rxLimit = opts.StreamingMode == GrblStreamingMode.Buffered
            ? Math.Clamp(opts.RxBufferSizeBytes, 32, GrblController.MaxRxBufferBytes)
            : GrblController.MaxRxBufferBytes;
        int ackTimeoutSeconds = opts.CommandAckTimeoutSeconds <= 0
            ? 0
            : Math.Max(opts.CommandAckTimeoutSeconds, minAckTimeoutSeconds);

        _activeTransport = transport;
        _isStreaming = true;
        clearLastStreamError();
        PeakRxBufferBytes = 0;
        PeakInFlightLines = 0;

        lock (streamLock)
        {
            _pendingLineBytes.Clear();
            _rxBufferUsed = 0;
            _activeAckTimeoutSeconds = ackTimeoutSeconds;
            _lastAckProgressTimestamp = timeProvider.GetTimestamp();
            _ackTimedOut = false;
            _ackWaiter.Reset();
        }

        using ITimer? watchdogTimer = ackTimeoutSeconds > 0
            ? timeProvider.CreateTimer(
                static state => ((GrblJobStreamer)state!).OnAckWatchdogTick(),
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
                string? streamError = getLastStreamError();
                if (streamError != null) throw new InvalidOperationException(streamError);

                int byteLen = Encoding.ASCII.GetByteCount(line) + eolBytes;
                if (byteLen > rxLimit)
                {
                    throw new InvalidOperationException(
                        $"G-code line ({byteLen} bytes) exceeds configured RX buffer ({rxLimit} bytes): {line}");
                }

                if (opts.StreamingMode == GrblStreamingMode.Buffered)
                {
                    await WaitForAckConditionAsync(false, byteLen, rxLimit, ackTimeoutSeconds, opts.StreamingMode, ct).ConfigureAwait(false);
                }

                lock (streamLock)
                {
                    _pendingLineBytes.Enqueue(byteLen);
                    _rxBufferUsed += byteLen;
                    if (_rxBufferUsed > PeakRxBufferBytes) PeakRxBufferBytes = _rxBufferUsed;
                    if (_pendingLineBytes.Count > PeakInFlightLines) PeakInFlightLines = _pendingLineBytes.Count;
                }

                log(LogDirection.Tx, line);
                await transport.SendLineAsync(line, ct).ConfigureAwait(false);
                sentCount++;
                progress?.Report(new JobProgress(sentCount, total, sentCount * 100.0 / total));

                if (opts.StreamingMode == GrblStreamingMode.Synchronous)
                {
                    await WaitForAckConditionAsync(true, 0, rxLimit, ackTimeoutSeconds, opts.StreamingMode, ct).ConfigureAwait(false);
                }
            }

            await WaitForAckConditionAsync(true, 0, rxLimit, ackTimeoutSeconds, opts.StreamingMode, ct).ConfigureAwait(false);
            progress?.Report(new JobProgress(total, total, 100.0));
        }
        finally
        {
            _isStreaming = false;
            _activeTransport = null;
            lock (streamLock)
            {
                _activeAckTimeoutSeconds = 0;
                _ackTimedOut = false;
            }
        }
    }

    public void ReleaseOnePendingLineLocked()
    {
        if (_pendingLineBytes.Count > 0)
        {
            int freed = _pendingLineBytes.Dequeue();
            _rxBufferUsed = Math.Max(0, _rxBufferUsed - freed);
        }
        _lastAckProgressTimestamp = timeProvider.GetTimestamp();
        _ackTimedOut = false;
        _ackWaiter.Signal();
    }

    public void RefreshClockForHoldLocked()
    {
        if (_isStreaming)
        {
            _lastAckProgressTimestamp = timeProvider.GetTimestamp();
            _ackTimedOut = false;
        }
    }

    public void ResetLocked()
    {
        _pendingLineBytes.Clear();
        _rxBufferUsed = 0;
        _ackTimedOut = false;
        _ackWaiter.Signal();
    }

    public void SignalLocked() => _ackWaiter.Signal();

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
            string? streamError = getLastStreamError();
            if (streamError != null) throw new InvalidOperationException(streamError);

            ValueTask<bool> waitTask;
            bool timedOut = false;
            lock (streamLock)
            {
                bool satisfied = waitForDrain
                    ? _pendingLineBytes.Count == 0
                    : _rxBufferUsed + byteLen <= rxLimit;
                if (satisfied) return;

                if (resetClock || getState() is GrblState.Hold or GrblState.Door)
                {
                    _lastAckProgressTimestamp = timeProvider.GetTimestamp();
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
        var transport = _activeTransport;
        if (transport is { IsConnected: true })
        {
            try { await transport.SendLineAsync("M5", CancellationToken.None).ConfigureAwait(false); } catch { }
        }

        throw new TimeoutException(
            $"Timed out after {timeoutSeconds}s waiting for GRBL 'ok' response ({mode} mode). Try Synchronous mode or check the serial connection.");
    }

    private void OnAckWatchdogTick()
    {
        if (isDisposed() || !_isStreaming) return;

        if (getState() is GrblState.Hold or GrblState.Door)
        {
            lock (streamLock)
            {
                _lastAckProgressTimestamp = timeProvider.GetTimestamp();
                _ackTimedOut = false;
            }
            return;
        }

        lock (streamLock)
        {
            int timeoutSeconds = _activeAckTimeoutSeconds;
            if (timeoutSeconds <= 0 || _pendingLineBytes.Count == 0)
            {
                _lastAckProgressTimestamp = timeProvider.GetTimestamp();
                _ackTimedOut = false;
                return;
            }

            if (timeProvider.GetElapsedTime(_lastAckProgressTimestamp).TotalSeconds >= timeoutSeconds)
            {
                _ackTimedOut = true;
                _ackWaiter.Signal();
            }
        }
    }
}
