namespace BeamScribe.Core.Grbl;

internal sealed class SerialWriteScheduler(
    int writeTimeoutMs,
    Func<SerialWriteChannel?> getChannel,
    Func<SerialWriteChannel?, bool> isChannelConnected,
    Action<string> onErrorOccurred)
{
    private const int AbortNone = 0;
    private const int AbortCallerCancel = 1;
    private const int AbortQueueCancel = 2;

    private readonly Lock _queueLock = new();
    private readonly Queue<EmergencyStopRequest> _emergencyStopQueue = new();
    private readonly Queue<byte> _realtimeQueue = new();
    private readonly Queue<LineWriteRequest> _lineQueue = new();
    private readonly SingleWaiterSignal _writerSignal = new();

    private bool _pendingStatusPoll;
    private bool _writerStopping;
    private Task? _writerTask;
    private long _writeQueueGeneration;
    private ICancellableWriteRequest? _activeRequest;
    private ReusableWriteCts? _activeWriteCts;
    private int _activeWriteAbortReason;
    private byte[] _writeBuffer = new byte[256];
    private string _lineEnding = "\n";
    private volatile bool _disposed;
    private int _emergencyStopPending;

    public void SetLineEnding(string lineEnding) => _lineEnding = lineEnding;

    public void StartAfterConnect()
    {
        lock (_queueLock)
        {
            _writerStopping = false;
            EnsureWriterStartedLocked();
        }
    }

    public void OnWriterTaskCompleted(Task? writerTask)
    {
        if (writerTask is null) return;
        lock (_queueLock)
        {
            if (!_disposed && ReferenceEquals(_writerTask, writerTask) && writerTask.IsCompleted)
            {
                _writerTask = null;
                _writerStopping = false;
            }
        }
    }

    public void MarkDisposed() => _disposed = true;

    public Task EnqueueLineAsync(string sanitizedLine, CancellationToken ct)
    {
        var request = new LineWriteRequest(OnCallerCanceled, sanitizedLine, ct);
        request.RegisterCallerCancellation();
        if (request.Task.IsCompleted)
        {
            request.DisposeRegistration();
            return request.Task;
        }

        bool enqueued = false;
        lock (_queueLock)
        {
            if (!_disposed && !_writerStopping && isChannelConnected(getChannel()))
            {
                request.Generation = _writeQueueGeneration;
                _lineQueue.Enqueue(request);
                EnsureWriterStartedLocked();
                _writerSignal.Signal();
                enqueued = true;
            }
        }

        if (!enqueued)
        {
            request.DisposeRegistration();
            if (_disposed)
            {
                return Task.FromException(new ObjectDisposedException(nameof(SerialGrblTransport)));
            }
            return Task.FromException(new InvalidOperationException("Serial port is not connected."));
        }

        return request.Task;
    }

    public Task EnqueueEmergencyStopAsync(CancellationToken ct)
    {
        CancelPendingWrites();

        var channel = getChannel();
        if (!isChannelConnected(channel) || _disposed)
        {
            return Task.Run(() => onErrorOccurred("Serial emergency stop (0x18) failed: Serial port is not connected."), ct);
        }

        Interlocked.Increment(ref _emergencyStopPending);

        var request = new EmergencyStopRequest(OnCallerCanceled, trackCompletion: true, ct);
        request.RegisterCallerCancellation();
        if (request.Task!.IsCompleted)
        {
            request.DisposeRegistration();
            Interlocked.Decrement(ref _emergencyStopPending);
            return request.Task;
        }

        bool enqueued = false;
        lock (_queueLock)
        {
            if (!_disposed && !_writerStopping && isChannelConnected(getChannel()))
            {
                _emergencyStopQueue.Enqueue(request);
                EnsureWriterStartedLocked();
                _writerSignal.Signal();
                enqueued = true;
            }
        }

        if (!enqueued)
        {
            request.DisposeRegistration();
            Interlocked.Decrement(ref _emergencyStopPending);
            return Task.Run(() => onErrorOccurred("Serial emergency stop (0x18) failed: Serial port is not connected."), ct);
        }

        return request.Task;
    }

    public void EnqueueRealtimeByte(byte value)
    {
        if (_disposed || !isChannelConnected(getChannel())) return;
        if (value != 0x18 && Volatile.Read(ref _emergencyStopPending) > 0) return;

        if (value == 0x18)
        {
            CancelPendingWrites();
            Interlocked.Increment(ref _emergencyStopPending);
            bool enqueued = false;
            lock (_queueLock)
            {
                if (!_disposed && !_writerStopping && isChannelConnected(getChannel()))
                {
                    _emergencyStopQueue.Enqueue(new EmergencyStopRequest(OnCallerCanceled, trackCompletion: false, CancellationToken.None));
                    EnsureWriterStartedLocked();
                    _writerSignal.Signal();
                    enqueued = true;
                }
            }
            if (!enqueued) Interlocked.Decrement(ref _emergencyStopPending);
            return;
        }

        lock (_queueLock)
        {
            if (_disposed || _writerStopping || getChannel() is null) return;
            if (value == (byte)'?') _pendingStatusPoll = true;
            else _realtimeQueue.Enqueue(value);
            EnsureWriterStartedLocked();
            _writerSignal.Signal();
        }
    }

    public void CancelPendingWrites(bool disposing = false)
    {
        List<LineWriteRequest>? canceledLines = null;
        ReusableWriteCts? ctsToCancel = null;

        lock (_queueLock)
        {
            _writeQueueGeneration++;
            if (_lineQueue.Count > 0)
            {
                canceledLines = new List<LineWriteRequest>(_lineQueue.Count);
                while (_lineQueue.Count > 0) canceledLines.Add(_lineQueue.Dequeue());
            }

            if (_activeRequest is LineWriteRequest || disposing)
            {
                if (_activeWriteAbortReason == AbortNone) _activeWriteAbortReason = AbortQueueCancel;
                ctsToCancel = DetachActiveWriteCtsLocked();
            }
        }

        if (ctsToCancel != null) SerialWriteExecutor.CancelDetachedWriteCts(ctsToCancel);
        if (canceledLines != null) SerialWriteExecutor.CancelQueuedLineRequests(canceledLines);
    }

    public Task? StopWriterAndDrainQueues(bool disposing)
    {
        List<LineWriteRequest>? canceledLines = null;
        List<EmergencyStopRequest>? failedEstops = null;
        ReusableWriteCts? ctsToCancel = null;
        Task? writerTask;

        lock (_queueLock)
        {
            _writerStopping = true;
            _writeQueueGeneration++;
            _pendingStatusPoll = false;
            _realtimeQueue.Clear();

            if (_lineQueue.Count > 0)
            {
                canceledLines = new List<LineWriteRequest>(_lineQueue.Count);
                while (_lineQueue.Count > 0) canceledLines.Add(_lineQueue.Dequeue());
            }

            if (_emergencyStopQueue.Count > 0)
            {
                failedEstops = new List<EmergencyStopRequest>(_emergencyStopQueue.Count);
                while (_emergencyStopQueue.Count > 0) failedEstops.Add(_emergencyStopQueue.Dequeue());
            }

            if (_activeWriteCts != null)
            {
                if (_activeWriteAbortReason == AbortNone) _activeWriteAbortReason = AbortQueueCancel;
                ctsToCancel = DetachActiveWriteCtsLocked();
            }

            writerTask = _writerTask;
            _writerSignal.Signal();
        }

        if (ctsToCancel != null) SerialWriteExecutor.CancelDetachedWriteCts(ctsToCancel);
        if (canceledLines != null) SerialWriteExecutor.CancelQueuedLineRequests(canceledLines);

        if (failedEstops != null)
        {
            foreach (var estop in failedEstops)
            {
                estop.DisposeRegistration();
                if (estop.CallerToken.IsCancellationRequested)
                {
                    estop.TrySetCanceled(estop.CallerToken);
                }
                else
                {
                    if (!disposing) onErrorOccurred("Serial emergency stop (0x18) failed: Serial port is not connected.");
                    estop.TrySetResult();
                }
                Interlocked.Decrement(ref _emergencyStopPending);
            }
        }

        return writerTask;
    }

    private void EnsureWriterStartedLocked()
    {
        if (_writerTask is null && !_writerStopping && !_disposed)
        {
            _writerTask = Task.Run(WriterLoopAsync);
        }
    }

    private async Task WriterLoopAsync()
    {
        try
        {
            while (true)
            {
                EmergencyStopRequest? estopRequest = null;
                byte realtimeByte = 0;
                bool hasRealtimeByte = false;
                LineWriteRequest? lineRequest = null;
                ValueTask<bool> waitTask = default;
                bool shouldWait = false;

                lock (_queueLock)
                {
                    if (_emergencyStopQueue.Count > 0) estopRequest = _emergencyStopQueue.Dequeue();
                    else if (_realtimeQueue.Count > 0) { realtimeByte = _realtimeQueue.Dequeue(); hasRealtimeByte = true; }
                    else if (_pendingStatusPoll) { _pendingStatusPoll = false; realtimeByte = (byte)'?'; hasRealtimeByte = true; }
                    else if (_lineQueue.Count > 0) lineRequest = _lineQueue.Dequeue();
                    else if (_writerStopping || _disposed) break;
                    else { waitTask = _writerSignal.WaitAsync(); shouldWait = true; }
                }

                if (shouldWait) { await waitTask.ConfigureAwait(false); continue; }
                if (estopRequest != null) await ProcessEmergencyStopAsync(estopRequest).ConfigureAwait(false);
                else if (hasRealtimeByte) await ProcessRealtimeByteAsync(realtimeByte).ConfigureAwait(false);
                else if (lineRequest != null) await ProcessLineRequestAsync(lineRequest).ConfigureAwait(false);
            }
        }
        finally
        {
            ReusableWriteCts? remaining;
            lock (_queueLock) { remaining = _activeWriteCts; _activeWriteCts = null; }
            remaining?.ReleaseUser();
        }
    }

    private async Task ProcessEmergencyStopAsync(EmergencyStopRequest request)
    {
        try
        {
            if (request.CallerToken.IsCancellationRequested) { request.TrySetCanceled(request.CallerToken); return; }
            var channel = getChannel();
            if (!isChannelConnected(channel))
            {
                onErrorOccurred("Serial emergency stop (0x18) failed: Serial port is not connected.");
                request.TrySetResult();
                return;
            }

            ReusableWriteCts currentWriteCts;
            CancellationToken writeToken;
            lock (_queueLock)
            {
                if (request.CallerToken.IsCancellationRequested) { request.TrySetCanceled(request.CallerToken); return; }
                if (_writerStopping || _disposed)
                {
                    onErrorOccurred("Serial emergency stop (0x18) failed: Serial port is not connected.");
                    request.TrySetResult();
                    return;
                }
                currentWriteCts = BeginActiveWriteLocked(request, out writeToken);
            }

            try
            {
                await SerialWriteExecutor.WriteWithAbortAsync(channel!, SerialWriteExecutor.GetSingleByteBuffer(0x18), writeToken).ConfigureAwait(false);
                request.TrySetResult();
            }
            catch (Exception ex)
            {
                int abortReason = ReadAbortReasonAndCheckCancel(currentWriteCts, out bool wasCtsCanceled);
                if (request.CallerToken.IsCancellationRequested || abortReason == AbortCallerCancel) request.TrySetCanceled(request.CallerToken);
                else if (abortReason == AbortNone && wasCtsCanceled) { onErrorOccurred($"Serial emergency stop (0x18) failed: Serial write timed out after {writeTimeoutMs} ms."); request.TrySetResult(); }
                else { onErrorOccurred($"Serial emergency stop (0x18) failed: {ex.Message}"); request.TrySetResult(); }
            }
            finally { ReleaseActiveWrite(currentWriteCts); }
        }
        finally
        {
            request.DisposeRegistration();
            Interlocked.Decrement(ref _emergencyStopPending);
        }
    }

    private async Task ProcessRealtimeByteAsync(byte value)
    {
        var channel = getChannel();
        if (!isChannelConnected(channel) || _writerStopping || _disposed) return;

        ReusableWriteCts currentWriteCts;
        CancellationToken writeToken;
        lock (_queueLock)
        {
            if (_writerStopping || _disposed) return;
            currentWriteCts = BeginActiveWriteLocked(request: null, out writeToken);
        }

        try
        {
            await SerialWriteExecutor.WriteWithAbortAsync(channel!, SerialWriteExecutor.GetSingleByteBuffer(value), writeToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (!_writerStopping && !_disposed && Volatile.Read(ref _emergencyStopPending) == 0)
            {
                onErrorOccurred($"Serial realtime write failed: {ex.Message}");
            }
        }
        finally { ReleaseActiveWrite(currentWriteCts); }
    }

    private async Task ProcessLineRequestAsync(LineWriteRequest request)
    {
        try
        {
            if (request.Task.IsCompleted) return;
            if (request.CallerToken.IsCancellationRequested) { request.TrySetCanceled(request.CallerToken); return; }
            var channel = getChannel();
            if (!isChannelConnected(channel)) { request.TrySetException(new InvalidOperationException("Serial port is not connected.")); return; }

            ReusableWriteCts currentWriteCts;
            CancellationToken writeToken;
            lock (_queueLock)
            {
                if (request.CallerToken.IsCancellationRequested) { request.TrySetCanceled(request.CallerToken); return; }
                if (_writerStopping || _disposed || request.Generation != _writeQueueGeneration) { request.TrySetCanceled(); return; }
                currentWriteCts = BeginActiveWriteLocked(request, out writeToken);
            }

            try
            {
                int byteCount = SerialWriteExecutor.EncodeLine(request.SanitizedLine, _lineEnding, ref _writeBuffer);
                await SerialWriteExecutor.WriteWithAbortAsync(channel!, _writeBuffer.AsMemory(0, byteCount), writeToken).ConfigureAwait(false);
                request.TrySetResult();
            }
            catch (Exception ex)
            {
                int abortReason = ReadAbortReasonAndCheckCancel(currentWriteCts, out bool wasCtsCanceled);
                if (request.CallerToken.IsCancellationRequested || abortReason == AbortCallerCancel) request.TrySetException(new OperationCanceledException(request.CallerToken));
                else if (abortReason == AbortQueueCancel) request.TrySetException(new OperationCanceledException("Serial write was cancelled.", ex));
                else if (wasCtsCanceled) request.TrySetException(new TimeoutException($"Serial write timed out after {writeTimeoutMs} ms.", ex));
                else request.TrySetException(ex);
            }
            finally { ReleaseActiveWrite(currentWriteCts); }
        }
        finally { request.DisposeRegistration(); }
    }

    private ReusableWriteCts BeginActiveWriteLocked(ICancellableWriteRequest? request, out CancellationToken writeToken)
    {
        _activeRequest = request;
        _activeWriteAbortReason = AbortNone;
        ReusableWriteCts writeCts = AcquireWriteCtsLocked();
        writeCts.Cts.CancelAfter(writeTimeoutMs);
        writeToken = writeCts.Cts.Token;
        return writeCts;
    }

    private ReusableWriteCts AcquireWriteCtsLocked()
    {
        if (_activeWriteCts is null) _activeWriteCts = new ReusableWriteCts();
        else if (!_activeWriteCts.Cts.TryReset())
        {
            var old = _activeWriteCts;
            _activeWriteCts = new ReusableWriteCts();
            old.ReleaseUser();
        }
        return _activeWriteCts;
    }

    private ReusableWriteCts? DetachActiveWriteCtsLocked()
    {
        var active = _activeWriteCts;
        if (active != null && active.TryAddUser())
        {
            _activeWriteCts = null;
            return active;
        }
        return null;
    }

    private int ReadAbortReasonAndCheckCancel(ReusableWriteCts currentWriteCts, out bool wasCtsCanceled)
    {
        lock (_queueLock)
        {
            wasCtsCanceled = currentWriteCts.Cts.IsCancellationRequested;
            return _activeWriteAbortReason;
        }
    }

    private void ReleaseActiveWrite(ReusableWriteCts? currentWriteCts)
    {
        if (currentWriteCts is null) return;
        ReusableWriteCts? toRelease = null;
        lock (_queueLock)
        {
            _activeRequest = null;
            _activeWriteAbortReason = AbortNone;
            if (ReferenceEquals(_activeWriteCts, currentWriteCts))
            {
                if (!currentWriteCts.Cts.TryReset()) { _activeWriteCts = null; toRelease = currentWriteCts; }
            }
            else toRelease = currentWriteCts;
        }
        toRelease?.ReleaseUser();
    }

    private void OnCallerCanceled(ICancellableWriteRequest req, CancellationToken token)
    {
        ReusableWriteCts? ctsToCancel = null;
        bool completeImmediately = false;
        lock (_queueLock)
        {
            if (ReferenceEquals(_activeRequest, req))
            {
                if (_activeWriteAbortReason == AbortNone) _activeWriteAbortReason = AbortCallerCancel;
                ctsToCancel = DetachActiveWriteCtsLocked();
            }
            else completeImmediately = true;
        }

        if (ctsToCancel != null) SerialWriteExecutor.CancelDetachedWriteCts(ctsToCancel);
        else if (completeImmediately) req.TrySetCanceled(token);
    }
}
