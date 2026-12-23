using System.Collections.Concurrent;

namespace BeamScribe.Core.Grbl;

/// <summary>
/// Thread-safe coalescing batcher that buffers console log lines and the latest <see cref="JobProgress"/>
/// snapshot and flushes them to a UI dispatcher at a bounded cadence (15-20 Hz by default).
/// </summary>
public sealed class GrblUiFlushBatcher : IProgress<JobProgress>, IDisposable
{
    public const int DefaultFlushIntervalMs = 60;

    private readonly Action<Action> _dispatch;
    private readonly Action<IReadOnlyList<string>, JobProgress?> _onFlush;
    private readonly TimeSpan _flushInterval;
    private readonly ConcurrentQueue<string> _logQueue = new();
    private readonly object _timerLock = new();

    private ITimer? _timer;
    private bool _timerRunning;
    private JobProgress? _pendingProgress;
    private int _dispatchScheduled;
    private int _immediateFlushRequested;
    private int _disposed;

    public GrblUiFlushBatcher(
        Action<Action> dispatch,
        Action<IReadOnlyList<string>, JobProgress?> onFlush,
        int flushIntervalMs = DefaultFlushIntervalMs,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(dispatch);
        ArgumentNullException.ThrowIfNull(onFlush);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(flushIntervalMs);

        _dispatch = dispatch;
        _onFlush = onFlush;
        _flushInterval = TimeSpan.FromMilliseconds(flushIntervalMs);
        _timer = (timeProvider ?? TimeProvider.System).CreateTimer(
            OnTimerTick,
            null,
            Timeout.InfiniteTimeSpan,
            Timeout.InfiniteTimeSpan);
    }

    public static string FormatLogEntry(GrblLogEntry entry)
    {
        string prefix = entry.Direction switch
        {
            LogDirection.Tx => ">>",
            LogDirection.Rx => "<<",
            _ => "**"
        };
        return $"{entry.Timestamp:HH:mm:ss} {prefix} {entry.Text}";
    }

    public void EnqueueLog(GrblLogEntry entry)
    {
        EnqueueLine(FormatLogEntry(entry));
    }

    public void EnqueueLine(string line)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        _logQueue.Enqueue(line);
        EnsureTimerRunning();
    }

    public void Report(JobProgress value)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        Interlocked.Exchange(ref _pendingProgress, value);
        EnsureTimerRunning();
    }

    /// <summary>
    /// Requests an immediate UI flush without waiting for the next timer tick (e.g. on alarm/error).
    /// Safe to call from any thread.
    /// </summary>
    public void RequestImmediateFlush()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        Interlocked.Exchange(ref _immediateFlushRequested, 1);
        ScheduleDispatch();
    }

    /// <summary>
    /// Synchronously drains all buffered console lines and pending progress on the caller's thread
    /// (intended to be called on the UI thread at terminal job state transitions).
    /// </summary>
    public void FlushNow()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        DrainAndApply();
        StopTimerIfIdle();
    }

    private void EnsureTimerRunning()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        lock (_timerLock)
        {
            if (_disposed != 0 || _timer == null || _timerRunning)
            {
                return;
            }

            _timer.Change(_flushInterval, _flushInterval);
            _timerRunning = true;
        }
    }

    private void StopTimerIfIdle()
    {
        if (!_logQueue.IsEmpty || Volatile.Read(ref _pendingProgress) != null)
        {
            return;
        }

        lock (_timerLock)
        {
            if (_disposed != 0 || _timer == null || !_timerRunning)
            {
                return;
            }

            if (_logQueue.IsEmpty && Volatile.Read(ref _pendingProgress) == null)
            {
                _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                _timerRunning = false;
            }
        }
    }

    private void OnTimerTick(object? state)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (_logQueue.IsEmpty && Volatile.Read(ref _pendingProgress) == null)
        {
            StopTimerIfIdle();
            return;
        }

        ScheduleDispatch();
    }

    private void ScheduleDispatch()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _dispatchScheduled, 1, 0) == 0)
        {
            _dispatch(FlushOnUiThread);
        }
    }

    private void FlushOnUiThread()
    {
        try
        {
            do
            {
                Interlocked.Exchange(ref _immediateFlushRequested, 0);
                DrainAndApply();
            }
            while (Interlocked.CompareExchange(ref _immediateFlushRequested, 0, 1) == 1
                   && Volatile.Read(ref _disposed) == 0);

            StopTimerIfIdle();
        }
        finally
        {
            Interlocked.Exchange(ref _dispatchScheduled, 0);
            if (Volatile.Read(ref _immediateFlushRequested) == 1 && Volatile.Read(ref _disposed) == 0)
            {
                ScheduleDispatch();
            }
        }
    }

    private void DrainAndApply()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        List<string>? batch = null;
        while (_logQueue.TryDequeue(out string? line))
        {
            batch ??= new List<string>();
            batch.Add(line);
        }

        JobProgress? progress = Interlocked.Exchange(ref _pendingProgress, null);

        if (batch != null || progress != null)
        {
            _onFlush(batch ?? (IReadOnlyList<string>)Array.Empty<string>(), progress);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        lock (_timerLock)
        {
            _timerRunning = false;
            _timer?.Dispose();
            _timer = null;
        }
    }
}
