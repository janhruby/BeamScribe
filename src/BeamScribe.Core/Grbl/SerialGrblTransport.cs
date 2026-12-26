using System.IO.Ports;
using System.Text;
using System.Threading.Tasks.Sources;

namespace BeamScribe.Core.Grbl;

public sealed class SerialGrblTransport : IGrblTransport
{
    public const string VirtualPortName = "[Virtual GRBL Simulator]";
    public const int MaxIncomingLineLength = 4096;

    internal const int WriteTimeoutMs = 2000;

    private const int AbortNone = 0;
    private const int AbortCallerCancel = 1;
    private const int AbortQueueCancel = 2;

    private static readonly byte[][] s_singleByteBuffers = CreateSingleByteBuffers();

    private SerialPort? _port;
    private SerialWriteChannel? _writeChannel;
    private CancellationTokenSource? _readCts;
    private Thread? _readThread;

    private readonly Lock _queueLock = new();
    private readonly Queue<EmergencyStopRequest> _emergencyStopQueue = new();
    private readonly Queue<byte> _realtimeQueue = new();
    private readonly Queue<LineWriteRequest> _lineQueue = new();
    private readonly WriterSignal _writerSignal = new();
    private bool _pendingStatusPoll;
    private bool _writerStopping;
    private Task? _writerTask;
    private long _writeQueueGeneration;

    private LineWriteRequest? _activeLineRequest;
    private EmergencyStopRequest? _activeEmergencyStopRequest;
    private ReusableWriteCts? _activeWriteCts;
    private int _activeWriteAbortReason;
    private byte[] _writeBuffer = new byte[256];

    private readonly int _writeTimeoutMs = WriteTimeoutMs;
    private string _lineEnding = "\n";
    private volatile bool _isReadLoopAlive;
    private volatile bool _disposed;
    private int _emergencyStopPending;

    public SerialGrblTransport()
    {
    }

    internal SerialGrblTransport(
        Func<Stream> streamProvider,
        Action? discardOutBuffer = null,
        Action<byte[], int, int>? writeSync = null,
        Func<bool>? isOpen = null,
        Action? onClose = null,
        int writeTimeoutMs = WriteTimeoutMs,
        string portName = "TEST_PORT")
    {
        ArgumentNullException.ThrowIfNull(streamProvider);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(writeTimeoutMs);

        _writeTimeoutMs = writeTimeoutMs;
        PortName = portName;
        _isReadLoopAlive = true;
        _writeChannel = new SerialWriteChannel(
            IsOpen: isOpen ?? (() => _isReadLoopAlive),
            GetBaseStream: streamProvider,
            DiscardOutBuffer: discardOutBuffer ?? (() => { }),
            WriteSync: writeSync ?? ((buf, offset, count) => streamProvider().Write(buf, offset, count)),
            Close: onClose);
    }

    public bool IsConnected => IsChannelConnected(_writeChannel);
    public string PortName { get; private set; } = string.Empty;

    public event Action<string>? LineReceived;
    public event Action<string>? ErrorOccurred;

    public static List<string> GetAvailablePorts()
    {
        var ports = new List<string> { VirtualPortName };
        try
        {
            var realPorts = SerialPort.GetPortNames()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);
            ports.AddRange(realPorts);
        }
        catch
        {
            // Ignore enumeration failure on restricted environments
        }
        return ports;
    }

    public static string? ResolveAutoConnectPort(IReadOnlyList<string> availablePorts, string? lastComPort)
    {
        var realPorts = availablePorts
            .Where(p => !string.IsNullOrWhiteSpace(p) &&
                        !string.Equals(p, VirtualPortName, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (realPorts.Count == 0) return null;

        if (!string.IsNullOrWhiteSpace(lastComPort) &&
            !string.Equals(lastComPort, VirtualPortName, StringComparison.OrdinalIgnoreCase))
        {
            var exact = realPorts.FirstOrDefault(p => string.Equals(p, lastComPort, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;
        }

        return realPorts.Count == 1 ? realPorts[0] : null;
    }

    public Task ConnectAsync(string port, int baudRate, CancellationToken ct = default)
        => ConnectAsync(port, baudRate, options: null, ct);

    public async Task ConnectAsync(string port, int baudRate, GrblConnectionOptions? options, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsConnected) throw new InvalidOperationException("Already connected.");
        ct.ThrowIfCancellationRequested();

        var opts = options ?? new GrblConnectionOptions();
        _lineEnding = opts.UseCrLfLineEndings ? "\r\n" : "\n";

        var sp = new SerialPort(port, baudRate, Parity.None, 8, StopBits.One)
        {
            NewLine = "\n",
            Encoding = Encoding.ASCII,
            DtrEnable = opts.DtrEnable,
            RtsEnable = opts.RtsEnable,
            ReadTimeout = 100,
            WriteTimeout = _writeTimeoutMs
        };

        using var cancelReg = ct.Register(() =>
        {
            try { if (sp.IsOpen) sp.Close(); } catch { }
        });

        try
        {
            await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                sp.Open();
            }, ct).ConfigureAwait(false);

            if (ct.IsCancellationRequested || _disposed)
            {
                try { if (sp.IsOpen) sp.Close(); } catch { }
                sp.Dispose();
                ObjectDisposedException.ThrowIf(_disposed, this);
                ct.ThrowIfCancellationRequested();
            }
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            try { if (sp.IsOpen) sp.Close(); } catch { }
            sp.Dispose();
            throw new OperationCanceledException(ct);
        }
        catch
        {
            try { if (sp.IsOpen) sp.Close(); } catch { }
            sp.Dispose();
            throw;
        }

        _port = sp;
        _writeChannel = new SerialWriteChannel(
            IsOpen: () => sp.IsOpen,
            GetBaseStream: () => sp.BaseStream,
            DiscardOutBuffer: sp.DiscardOutBuffer,
            WriteSync: (buf, offset, count) => sp.Write(buf, offset, count),
            Close: null);
        PortName = port;
        _readCts = new CancellationTokenSource();
        _isReadLoopAlive = true;

        lock (_queueLock)
        {
            _writerStopping = false;
            EnsureWriterStartedLocked();
        }

        var token = _readCts.Token;
        _readThread = new Thread(() => ReadLoop(sp, token))
        {
            IsBackground = true,
            Name = $"BeamScribe Serial Reader ({port})"
        };
        _readThread.Start();
    }

    public async Task DisconnectAsync()
    {
        var port = _port;
        var channel = _writeChannel;
        var thread = _readThread;
        var cts = _readCts;

        _isReadLoopAlive = false;
        _port = null;
        _writeChannel = null;
        _readThread = null;
        _readCts = null;
        PortName = string.Empty;

        Task? writerTask = StopWriterAndDrainQueues(disposing: false);

        if (cts != null)
        {
            try
            {
                await cts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
            }
        }

        if (port != null)
        {
            try
            {
                if (port.IsOpen) port.Close();
            }
            catch { }
            port.Dispose();
        }
        else if (channel?.Close != null)
        {
            try
            {
                channel.Close();
            }
            catch { }
        }

        if (writerTask != null)
        {
            try
            {
                await writerTask.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
            catch
            {
            }

            lock (_queueLock)
            {
                if (!_disposed && ReferenceEquals(_writerTask, writerTask) && writerTask.IsCompleted)
                {
                    _writerTask = null;
                    _writerStopping = false;
                }
            }
        }

        if (thread != null && thread.IsAlive)
        {
            await Task.Run(() => thread.Join(1000)).ConfigureAwait(false);
        }

        cts?.Dispose();
    }

    public Task SendLineAsync(string line, CancellationToken ct = default)
    {
        var channel = _writeChannel;
        if (!IsChannelConnected(channel))
        {
            return Task.FromException(new InvalidOperationException("Serial port is not connected."));
        }

        string sanitized = line.TrimEnd('\r', '\n');
        if (sanitized.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0)
        {
            return Task.FromException(new ArgumentException("Serial line cannot contain embedded line breaks or null characters.", nameof(line)));
        }

        if (_disposed)
        {
            return Task.FromException(new ObjectDisposedException(nameof(SerialGrblTransport)));
        }

        if (ct.IsCancellationRequested)
        {
            return Task.FromCanceled(ct);
        }

        var request = new LineWriteRequest(this, sanitized, ct);
        request.RegisterCallerCancellation();
        if (request.Task.IsCompleted)
        {
            request.DisposeRegistration();
            return request.Task;
        }

        bool enqueued = false;
        lock (_queueLock)
        {
            if (!_disposed && !_writerStopping && IsChannelConnected(_writeChannel))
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

    public Task SendEmergencyStopAsync(CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested)
        {
            return Task.FromCanceled(ct);
        }

        CancelPendingWrites();

        var channel = _writeChannel;
        if (!IsChannelConnected(channel) || _disposed)
        {
            return Task.Run(() =>
            {
                ErrorOccurred?.Invoke("Serial emergency stop (0x18) failed: Serial port is not connected.");
            }, ct);
        }

        Interlocked.Increment(ref _emergencyStopPending);

        var request = new EmergencyStopRequest(this, ct, trackCompletion: true);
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
            if (!_disposed && !_writerStopping && IsChannelConnected(_writeChannel))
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
            return Task.Run(() =>
            {
                ErrorOccurred?.Invoke("Serial emergency stop (0x18) failed: Serial port is not connected.");
            }, ct);
        }

        return request.Task;
    }

    public void SendRealtimeByte(byte value)
    {
        if (_disposed) return;
        var channel = _writeChannel;
        if (!IsChannelConnected(channel)) return;
        if (value != 0x18 && Volatile.Read(ref _emergencyStopPending) > 0) return;

        if (value == 0x18)
        {
            CancelPendingWrites();
            Interlocked.Increment(ref _emergencyStopPending);
            bool enqueued = false;
            lock (_queueLock)
            {
                if (!_disposed && !_writerStopping && IsChannelConnected(_writeChannel))
                {
                    _emergencyStopQueue.Enqueue(new EmergencyStopRequest(this, CancellationToken.None, trackCompletion: false));
                    EnsureWriterStartedLocked();
                    _writerSignal.Signal();
                    enqueued = true;
                }
            }

            if (!enqueued)
            {
                Interlocked.Decrement(ref _emergencyStopPending);
            }
            return;
        }

        lock (_queueLock)
        {
            if (_disposed || _writerStopping || _writeChannel is null) return;

            if (value == (byte)'?')
            {
                _pendingStatusPoll = true;
            }
            else
            {
                _realtimeQueue.Enqueue(value);
            }

            EnsureWriterStartedLocked();
            _writerSignal.Signal();
        }
    }

    internal void CancelPendingWrites(bool disposing = false)
    {
        List<LineWriteRequest>? canceledLines = null;
        ReusableWriteCts? ctsToCancel = null;

        lock (_queueLock)
        {
            _writeQueueGeneration++;

            if (_lineQueue.Count > 0)
            {
                canceledLines = new List<LineWriteRequest>(_lineQueue.Count);
                while (_lineQueue.Count > 0)
                {
                    canceledLines.Add(_lineQueue.Dequeue());
                }
            }

            if (_activeLineRequest != null || disposing)
            {
                if (_activeWriteAbortReason == AbortNone)
                {
                    _activeWriteAbortReason = AbortQueueCancel;
                }
                ctsToCancel = DetachActiveWriteCtsLocked();
            }
        }

        if (ctsToCancel != null)
        {
            CancelDetachedWriteCts(ctsToCancel);
        }

        if (canceledLines != null)
        {
            CancelQueuedLineRequests(canceledLines);
        }
    }

    private Task? StopWriterAndDrainQueues(bool disposing)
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
                while (_lineQueue.Count > 0)
                {
                    canceledLines.Add(_lineQueue.Dequeue());
                }
            }

            if (_emergencyStopQueue.Count > 0)
            {
                failedEstops = new List<EmergencyStopRequest>(_emergencyStopQueue.Count);
                while (_emergencyStopQueue.Count > 0)
                {
                    failedEstops.Add(_emergencyStopQueue.Dequeue());
                }
            }

            if (_activeWriteCts != null)
            {
                if (_activeWriteAbortReason == AbortNone)
                {
                    _activeWriteAbortReason = AbortQueueCancel;
                }
                ctsToCancel = DetachActiveWriteCtsLocked();
            }

            writerTask = _writerTask;
            _writerSignal.Signal();
        }

        if (ctsToCancel != null)
        {
            CancelDetachedWriteCts(ctsToCancel);
        }

        if (canceledLines != null)
        {
            CancelQueuedLineRequests(canceledLines);
        }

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
                    if (!disposing)
                    {
                        ErrorOccurred?.Invoke("Serial emergency stop (0x18) failed: Serial port is not connected.");
                    }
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
                    // Lane 0: Emergency Stop (highest priority)
                    if (_emergencyStopQueue.Count > 0)
                    {
                        estopRequest = _emergencyStopQueue.Dequeue();
                    }
                    // Lane 1: Realtime bytes (FIFO for control bytes, coalesced slot for '?')
                    else if (_realtimeQueue.Count > 0)
                    {
                        realtimeByte = _realtimeQueue.Dequeue();
                        hasRealtimeByte = true;
                    }
                    else if (_pendingStatusPoll)
                    {
                        _pendingStatusPoll = false;
                        realtimeByte = (byte)'?';
                        hasRealtimeByte = true;
                    }
                    // Lane 2: G-code lines
                    else if (_lineQueue.Count > 0)
                    {
                        lineRequest = _lineQueue.Dequeue();
                    }
                    else if (_writerStopping || _disposed)
                    {
                        break;
                    }
                    else
                    {
                        waitTask = _writerSignal.WaitAsync();
                        shouldWait = true;
                    }
                }

                if (shouldWait)
                {
                    await waitTask.ConfigureAwait(false);
                    continue;
                }

                if (estopRequest != null)
                {
                    await ProcessEmergencyStopAsync(estopRequest).ConfigureAwait(false);
                }
                else if (hasRealtimeByte)
                {
                    await ProcessRealtimeByteAsync(realtimeByte).ConfigureAwait(false);
                }
                else if (lineRequest != null)
                {
                    await ProcessLineRequestAsync(lineRequest).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            ReusableWriteCts? remaining = null;
            lock (_queueLock)
            {
                remaining = _activeWriteCts;
                _activeWriteCts = null;
            }
            remaining?.ReleaseUser();
        }
    }

    private async Task ProcessEmergencyStopAsync(EmergencyStopRequest request)
    {
        try
        {
            if (request.CallerToken.IsCancellationRequested)
            {
                request.TrySetCanceled(request.CallerToken);
                return;
            }

            var channel = _writeChannel;
            if (!IsChannelConnected(channel))
            {
                ErrorOccurred?.Invoke("Serial emergency stop (0x18) failed: Serial port is not connected.");
                request.TrySetResult();
                return;
            }

            ReusableWriteCts? currentWriteCts = null;
            CancellationToken writeToken;
            lock (_queueLock)
            {
                if (request.CallerToken.IsCancellationRequested)
                {
                    request.TrySetCanceled(request.CallerToken);
                    return;
                }

                if (_writerStopping || _disposed)
                {
                    ErrorOccurred?.Invoke("Serial emergency stop (0x18) failed: Serial port is not connected.");
                    request.TrySetResult();
                    return;
                }

                _activeEmergencyStopRequest = request;
                _activeWriteAbortReason = AbortNone;
                currentWriteCts = AcquireWriteCtsLocked();
                currentWriteCts.Cts.CancelAfter(_writeTimeoutMs);
                writeToken = currentWriteCts.Cts.Token;
            }

            CancellationTokenRegistration cancelReg = default;
            try
            {
                cancelReg = writeToken.UnsafeRegister(
                    static state => SafeDiscardOutBuffer((SerialWriteChannel)state!),
                    channel!);

                Stream stream = channel!.GetBaseStream();
                await stream.WriteAsync(s_singleByteBuffers[0x18].AsMemory(), writeToken).ConfigureAwait(false);
                request.TrySetResult();
            }
            catch (Exception ex)
            {
                int abortReason = ReadAbortReasonAndCheckCancel(currentWriteCts, out bool wasCtsCanceled);
                if (request.CallerToken.IsCancellationRequested || abortReason == AbortCallerCancel)
                {
                    request.TrySetCanceled(request.CallerToken);
                }
                else if (abortReason == AbortNone && wasCtsCanceled)
                {
                    ErrorOccurred?.Invoke($"Serial emergency stop (0x18) failed: Serial write timed out after {_writeTimeoutMs} ms.");
                    request.TrySetResult();
                }
                else
                {
                    ErrorOccurred?.Invoke($"Serial emergency stop (0x18) failed: {ex.Message}");
                    request.TrySetResult();
                }
            }
            finally
            {
                cancelReg.Dispose();
                ReleaseActiveWrite(currentWriteCts);
            }
        }
        finally
        {
            request.DisposeRegistration();
            Interlocked.Decrement(ref _emergencyStopPending);
        }
    }

    private async Task ProcessRealtimeByteAsync(byte value)
    {
        var channel = _writeChannel;
        if (!IsChannelConnected(channel) || _writerStopping || _disposed) return;

        ReusableWriteCts? currentWriteCts = null;
        CancellationToken writeToken;
        lock (_queueLock)
        {
            if (_writerStopping || _disposed) return;
            _activeWriteAbortReason = AbortNone;
            currentWriteCts = AcquireWriteCtsLocked();
            currentWriteCts.Cts.CancelAfter(_writeTimeoutMs);
            writeToken = currentWriteCts.Cts.Token;
        }

        CancellationTokenRegistration cancelReg = default;
        try
        {
            cancelReg = writeToken.UnsafeRegister(
                static state => SafeDiscardOutBuffer((SerialWriteChannel)state!),
                channel!);

            Stream stream = channel!.GetBaseStream();
            await stream.WriteAsync(s_singleByteBuffers[value].AsMemory(), writeToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (!_writerStopping && !_disposed && Volatile.Read(ref _emergencyStopPending) == 0)
            {
                ErrorOccurred?.Invoke($"Serial realtime write failed: {ex.Message}");
            }
        }
        finally
        {
            cancelReg.Dispose();
            ReleaseActiveWrite(currentWriteCts);
        }
    }

    private async Task ProcessLineRequestAsync(LineWriteRequest request)
    {
        try
        {
            if (request.Task.IsCompleted)
            {
                return;
            }

            if (request.CallerToken.IsCancellationRequested)
            {
                request.TrySetCanceled(request.CallerToken);
                return;
            }

            var channel = _writeChannel;
            if (!IsChannelConnected(channel))
            {
                request.TrySetException(new InvalidOperationException("Serial port is not connected."));
                return;
            }

            ReusableWriteCts? currentWriteCts = null;
            CancellationToken writeToken;
            lock (_queueLock)
            {
                if (request.CallerToken.IsCancellationRequested)
                {
                    request.TrySetCanceled(request.CallerToken);
                    return;
                }

                if (_writerStopping || _disposed || request.Generation != _writeQueueGeneration)
                {
                    request.TrySetCanceled();
                    return;
                }

                _activeLineRequest = request;
                _activeWriteAbortReason = AbortNone;
                currentWriteCts = AcquireWriteCtsLocked();
                currentWriteCts.Cts.CancelAfter(_writeTimeoutMs);
                writeToken = currentWriteCts.Cts.Token;
            }

            CancellationTokenRegistration cancelReg = default;
            try
            {
                string sanitized = request.SanitizedLine;
                string lineEnding = _lineEnding;
                int maxBytes = Encoding.ASCII.GetMaxByteCount(sanitized.Length + lineEnding.Length);
                if (_writeBuffer.Length < maxBytes)
                {
                    int newSize = Math.Max(maxBytes, _writeBuffer.Length * 2);
                    _writeBuffer = new byte[newSize];
                }

                int byteCount = Encoding.ASCII.GetBytes(sanitized, _writeBuffer);
                byteCount += Encoding.ASCII.GetBytes(lineEnding, _writeBuffer.AsSpan(byteCount));

                cancelReg = writeToken.UnsafeRegister(
                    static state => SafeDiscardOutBuffer((SerialWriteChannel)state!),
                    channel!);

                Stream stream = channel!.GetBaseStream();
                await stream.WriteAsync(_writeBuffer.AsMemory(0, byteCount), writeToken).ConfigureAwait(false);
                request.TrySetResult();
            }
            catch (Exception ex)
            {
                int abortReason = ReadAbortReasonAndCheckCancel(currentWriteCts, out bool wasCtsCanceled);
                if (request.CallerToken.IsCancellationRequested || abortReason == AbortCallerCancel)
                {
                    request.TrySetException(new OperationCanceledException(request.CallerToken));
                }
                else if (abortReason == AbortQueueCancel)
                {
                    request.TrySetException(new OperationCanceledException("Serial write was cancelled.", ex));
                }
                else if (wasCtsCanceled)
                {
                    request.TrySetException(new TimeoutException($"Serial write timed out after {_writeTimeoutMs} ms.", ex));
                }
                else
                {
                    request.TrySetException(ex);
                }
            }
            finally
            {
                cancelReg.Dispose();
                ReleaseActiveWrite(currentWriteCts);
            }
        }
        finally
        {
            request.DisposeRegistration();
        }
    }

    private ReusableWriteCts AcquireWriteCtsLocked()
    {
        if (_activeWriteCts is null)
        {
            _activeWriteCts = new ReusableWriteCts();
        }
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
            _activeLineRequest = null;
            _activeEmergencyStopRequest = null;
            _activeWriteAbortReason = AbortNone;

            if (ReferenceEquals(_activeWriteCts, currentWriteCts))
            {
                if (!currentWriteCts.Cts.TryReset())
                {
                    _activeWriteCts = null;
                    toRelease = currentWriteCts;
                }
            }
            else
            {
                toRelease = currentWriteCts;
            }
        }

        toRelease?.ReleaseUser();
    }

    private static void CancelDetachedWriteCts(ReusableWriteCts ctsToCancel)
    {
        try
        {
            ctsToCancel.Cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            ctsToCancel.ReleaseUser();
        }
    }

    private static void CancelQueuedLineRequests(List<LineWriteRequest> requests)
    {
        foreach (var req in requests)
        {
            req.DisposeRegistration();
            if (req.CallerToken.IsCancellationRequested)
            {
                req.TrySetCanceled(req.CallerToken);
            }
            else
            {
                req.TrySetException(new OperationCanceledException("Serial write was cancelled."));
            }
        }
    }

    private void OnLineCallerCanceled(LineWriteRequest req, CancellationToken token)
    {
        ReusableWriteCts? ctsToCancel = null;
        bool completeImmediately = false;
        lock (_queueLock)
        {
            if (ReferenceEquals(_activeLineRequest, req))
            {
                if (_activeWriteAbortReason == AbortNone)
                {
                    _activeWriteAbortReason = AbortCallerCancel;
                }
                ctsToCancel = DetachActiveWriteCtsLocked();
            }
            else
            {
                completeImmediately = true;
            }
        }

        if (ctsToCancel != null)
        {
            CancelDetachedWriteCts(ctsToCancel);
        }
        else if (completeImmediately)
        {
            req.TrySetCanceled(token);
        }
    }

    private void OnEmergencyStopCallerCanceled(EmergencyStopRequest req, CancellationToken token)
    {
        ReusableWriteCts? ctsToCancel = null;
        bool completeImmediately = false;
        lock (_queueLock)
        {
            if (ReferenceEquals(_activeEmergencyStopRequest, req))
            {
                if (_activeWriteAbortReason == AbortNone)
                {
                    _activeWriteAbortReason = AbortCallerCancel;
                }
                ctsToCancel = DetachActiveWriteCtsLocked();
            }
            else
            {
                completeImmediately = true;
            }
        }

        if (ctsToCancel != null)
        {
            CancelDetachedWriteCts(ctsToCancel);
        }
        else if (completeImmediately)
        {
            req.TrySetCanceled(token);
        }
    }

    private static void SafeDiscardOutBuffer(SerialWriteChannel channel)
    {
        try
        {
            channel.DiscardOutBuffer();
        }
        catch
        {
            // Best-effort abort of in-flight overlapped serial write; ignore port close/dispose races.
        }
    }

    private bool IsChannelConnected(SerialWriteChannel? channel)
    {
        if (channel is null || !_isReadLoopAlive) return false;
        try
        {
            return channel.IsOpen();
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static byte[][] CreateSingleByteBuffers()
    {
        var buffers = new byte[256][];
        for (int i = 0; i < 256; i++)
        {
            buffers[i] = [(byte)i];
        }
        return buffers;
    }

    internal sealed record SerialWriteChannel(
        Func<bool> IsOpen,
        Func<Stream> GetBaseStream,
        Action DiscardOutBuffer,
        Action<byte[], int, int> WriteSync,
        Action? Close);

    private sealed class ReusableWriteCts
    {
        private int _users = 1;
        public CancellationTokenSource Cts { get; } = new();

        public bool TryAddUser()
        {
            int current;
            do
            {
                current = Volatile.Read(ref _users);
                if (current == 0) return false;
            }
            while (Interlocked.CompareExchange(ref _users, current + 1, current) != current);
            return true;
        }

        public void ReleaseUser()
        {
            if (Interlocked.Decrement(ref _users) == 0)
            {
                Cts.Dispose();
            }
        }
    }

    private sealed class LineWriteRequest : TaskCompletionSource
    {
        private readonly SerialGrblTransport _owner;
        private CancellationTokenRegistration _callerCancelReg;

        public LineWriteRequest(SerialGrblTransport owner, string sanitizedLine, CancellationToken callerToken)
            : base(TaskCreationOptions.RunContinuationsAsynchronously)
        {
            _owner = owner;
            SanitizedLine = sanitizedLine;
            CallerToken = callerToken;
        }

        public string SanitizedLine { get; }
        public CancellationToken CallerToken { get; }
        public long Generation { get; set; }

        public void RegisterCallerCancellation()
        {
            if (CallerToken.CanBeCanceled)
            {
                _callerCancelReg = CallerToken.UnsafeRegister(
                    static (state, token) => ((LineWriteRequest)state!).OnCallerCanceled(token),
                    this);
            }
        }

        public void DisposeRegistration()
        {
            _callerCancelReg.Dispose();
        }

        private void OnCallerCanceled(CancellationToken token)
        {
            _owner.OnLineCallerCanceled(this, token);
        }
    }

    private sealed class EmergencyStopRequest
    {
        private readonly SerialGrblTransport _owner;
        private readonly TaskCompletionSource? _tcs;
        private CancellationTokenRegistration _callerCancelReg;

        public EmergencyStopRequest(SerialGrblTransport owner, CancellationToken callerToken, bool trackCompletion)
        {
            _owner = owner;
            CallerToken = callerToken;
            if (trackCompletion)
            {
                _tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        public CancellationToken CallerToken { get; }
        public Task? Task => _tcs?.Task;

        public void RegisterCallerCancellation()
        {
            if (CallerToken.CanBeCanceled)
            {
                _callerCancelReg = CallerToken.UnsafeRegister(
                    static (state, token) => ((EmergencyStopRequest)state!).OnCallerCanceled(token),
                    this);
            }
        }

        public void DisposeRegistration() => _callerCancelReg.Dispose();
        public void TrySetResult() => _tcs?.TrySetResult();
        public void TrySetCanceled(CancellationToken token) => _tcs?.TrySetCanceled(token);

        private void OnCallerCanceled(CancellationToken token)
        {
            _owner.OnEmergencyStopCallerCanceled(this, token);
        }
    }

    private sealed class WriterSignal : IValueTaskSource<bool>
    {
        private ManualResetValueTaskSourceCore<bool> _core;
        private bool _isWaiting;

        public WriterSignal()
        {
            _core.RunContinuationsAsynchronously = true;
        }

        public ValueTask<bool> WaitAsync()
        {
            _core.Reset();
            _isWaiting = true;
            return new ValueTask<bool>(this, _core.Version);
        }

        public void Signal()
        {
            if (_isWaiting)
            {
                _isWaiting = false;
                _core.SetResult(true);
            }
        }

        public bool GetResult(short token) => _core.GetResult(token);
        public ValueTaskSourceStatus GetStatus(short token) => _core.GetStatus(token);
        public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags)
            => _core.OnCompleted(continuation, state, token, flags);
    }

    private void ReadLoop(SerialPort sp, CancellationToken ct)
    {
        var buffer = new byte[1024];
        var sb = new StringBuilder();
        bool discardingOversizedLine = false;

        try
        {
            while (!ct.IsCancellationRequested && sp.IsOpen)
            {
                try
                {
                    int read = sp.Read(buffer, 0, buffer.Length);
                    if (read == 0) continue;

                    for (int i = 0; i < read; i++)
                    {
                        char c = (char)buffer[i];
                        if (c == '\n')
                        {
                            if (discardingOversizedLine)
                            {
                                discardingOversizedLine = false;
                                sb.Clear();
                                continue;
                            }

                            string line = sb.ToString().Trim();
                            sb.Clear();
                            if (line.Length > 0)
                            {
                                LineReceived?.Invoke(line);
                            }
                        }
                        else if (c != '\r')
                        {
                            if (discardingOversizedLine) continue;
                            if (sb.Length >= MaxIncomingLineLength)
                            {
                                sb.Clear();
                                discardingOversizedLine = true;
                                ErrorOccurred?.Invoke($"Serial line exceeded maximum length ({MaxIncomingLineLength} chars) and was discarded.");
                                continue;
                            }
                            sb.Append(c);
                        }
                    }
                }
                catch (TimeoutException)
                {
                    continue;
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (!ct.IsCancellationRequested)
                    {
                        ErrorOccurred?.Invoke($"Serial read error: {ex.Message}");
                    }
                    break;
                }
            }
        }
        finally
        {
            _isReadLoopAlive = false;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _isReadLoopAlive = false;
        var channel = _writeChannel;
        _writeChannel = null;
        StopWriterAndDrainQueues(disposing: true);
        _readCts?.Cancel();
        try { _port?.Close(); } catch { }
        _port?.Dispose();
        _port = null;
        try { channel?.Close?.Invoke(); } catch { }
        try { _readThread?.Join(500); } catch { }
        _readThread = null;
        _readCts?.Dispose();
        _readCts = null;
    }
}
