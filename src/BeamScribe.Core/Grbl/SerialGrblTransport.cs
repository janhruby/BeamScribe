using System.IO.Ports;
using System.Text;

namespace BeamScribe.Core.Grbl;

public sealed class SerialGrblTransport : IGrblTransport
{
    public const string VirtualPortName = "[Virtual GRBL Simulator]";
    public const int MaxIncomingLineLength = 4096;

    internal const int WriteTimeoutMs = 2000;
    private const int EmergencyStopWriteLockTimeoutMs = 500;

    private SerialPort? _port;
    private SerialWriteChannel? _writeChannel;
    private CancellationTokenSource? _readCts;
    private Thread? _readThread;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly object _writeCancelLock = new();
    private CancellationTokenSource? _writeQueueCts = new();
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

        CancelPendingWrites();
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

        if (thread != null && thread.IsAlive)
        {
            await Task.Run(() => thread.Join(1000)).ConfigureAwait(false);
        }

        cts?.Dispose();
    }

    public async Task SendLineAsync(string line, CancellationToken ct = default)
    {
        var channel = _writeChannel;
        if (!IsChannelConnected(channel))
        {
            throw new InvalidOperationException("Serial port is not connected.");
        }

        string sanitized = line.TrimEnd('\r', '\n');
        if (sanitized.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0)
        {
            throw new ArgumentException("Serial line cannot contain embedded line breaks or null characters.", nameof(line));
        }

        CancellationTokenSource linkedCts;
        lock (_writeCancelLock)
        {
            ObjectDisposedException.ThrowIf(_disposed || _writeQueueCts is null, this);
            linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _writeQueueCts.Token);
        }

        using (linkedCts)
        {
            bool lockAcquired = false;
            try
            {
                try
                {
                    await _writeLock.WaitAsync(linkedCts.Token).ConfigureAwait(false);
                    lockAcquired = true;
                }
                catch (ObjectDisposedException) when (linkedCts.IsCancellationRequested)
                {
                    if (ct.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(ct);
                    }

                    throw new OperationCanceledException("Serial write was cancelled.", linkedCts.Token);
                }

                linkedCts.Token.ThrowIfCancellationRequested();
                channel = _writeChannel;
                if (!IsChannelConnected(channel))
                {
                    throw new InvalidOperationException("Serial port is not connected.");
                }

                byte[] bytes = Encoding.ASCII.GetBytes(sanitized + _lineEnding);
                await WriteBufferAsync(
                    channel!,
                    bytes,
                    cancelToken: linkedCts.Token,
                    callerToken: ct,
                    timeoutMs: _writeTimeoutMs).ConfigureAwait(false);
            }
            finally
            {
                if (lockAcquired)
                {
                    try { _writeLock.Release(); } catch (ObjectDisposedException) { }
                }
            }
        }
    }

    public Task SendEmergencyStopAsync(CancellationToken ct = default)
    {
        CancelPendingWrites();
        Interlocked.Increment(ref _emergencyStopPending);

        return Task.Run(async () =>
        {
            bool lockAcquired = false;
            try
            {
                var channel = _writeChannel;
                if (!IsChannelConnected(channel))
                {
                    ErrorOccurred?.Invoke("Serial emergency stop (0x18) failed: Serial port is not connected.");
                    return;
                }

                lockAcquired = await _writeLock.WaitAsync(EmergencyStopWriteLockTimeoutMs, ct).ConfigureAwait(false);
                if (!lockAcquired)
                {
                    ErrorOccurred?.Invoke("Serial emergency stop (0x18) failed: Timed out waiting for serial write lock.");
                    return;
                }

                channel = _writeChannel;
                if (!IsChannelConnected(channel))
                {
                    ErrorOccurred?.Invoke("Serial emergency stop (0x18) failed: Serial port is not connected.");
                    return;
                }

                byte[] buf = [0x18];
                await WriteBufferAsync(
                    channel!,
                    buf,
                    cancelToken: ct,
                    callerToken: ct,
                    timeoutMs: _writeTimeoutMs).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                ErrorOccurred?.Invoke($"Serial emergency stop (0x18) failed: {ex.Message}");
            }
            finally
            {
                if (lockAcquired)
                {
                    try { _writeLock.Release(); } catch (ObjectDisposedException) { }
                }
                Interlocked.Decrement(ref _emergencyStopPending);
            }
        }, ct);
    }

    public void SendRealtimeByte(byte value)
    {
        var channel = _writeChannel;
        if (!IsChannelConnected(channel)) return;
        if (value != 0x18 && Volatile.Read(ref _emergencyStopPending) > 0) return;

        bool lockAcquired;
        try
        {
            lockAcquired = _writeLock.Wait(EmergencyStopWriteLockTimeoutMs);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        if (!lockAcquired)
        {
            if (value == 0x18)
            {
                ErrorOccurred?.Invoke("Serial emergency stop (0x18) failed: Timed out waiting for serial write lock.");
            }
            return;
        }

        try
        {
            channel = _writeChannel;
            if (!IsChannelConnected(channel)) return;
            byte[] buf = [value];
            channel!.WriteSync(buf, 0, 1);
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke($"Serial realtime write failed: {ex.Message}");
        }
        finally
        {
            try { _writeLock.Release(); } catch (ObjectDisposedException) { }
        }
    }

    internal void CancelPendingWrites(bool disposing = false)
    {
        CancellationTokenSource? oldCts;
        lock (_writeCancelLock)
        {
            oldCts = _writeQueueCts;
            _writeQueueCts = (disposing || _disposed) ? null : new CancellationTokenSource();
        }

        if (oldCts != null)
        {
            try { oldCts.Cancel(); } catch { }
            oldCts.Dispose();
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

    internal static async Task WriteBufferAsync(
        SerialWriteChannel channel,
        byte[] bytes,
        CancellationToken cancelToken,
        CancellationToken callerToken,
        int timeoutMs)
    {
        using var timeoutCts = new CancellationTokenSource(timeoutMs);
        using var writeCts = CancellationTokenSource.CreateLinkedTokenSource(cancelToken, timeoutCts.Token);
        using var cancelReg = writeCts.Token.Register(() =>
        {
            try
            {
                channel.DiscardOutBuffer();
            }
            catch
            {
                // Best-effort abort of in-flight overlapped serial write; ignore port close/dispose races.
            }
        });

        try
        {
            Stream stream = channel.GetBaseStream();
            await stream.WriteAsync(bytes.AsMemory(), writeCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (cancelToken.IsCancellationRequested)
        {
            if (callerToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(callerToken);
            }

            throw new OperationCanceledException("Serial write was cancelled.", ex, cancelToken);
        }
        catch (Exception ex) when (timeoutCts.IsCancellationRequested)
        {
            throw new TimeoutException($"Serial write timed out after {timeoutMs} ms.", ex);
        }
    }

    internal sealed record SerialWriteChannel(
        Func<bool> IsOpen,
        Func<Stream> GetBaseStream,
        Action DiscardOutBuffer,
        Action<byte[], int, int> WriteSync,
        Action? Close);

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
        CancelPendingWrites(disposing: true);
        _readCts?.Cancel();
        try { _port?.Close(); } catch { }
        _port?.Dispose();
        _port = null;
        try { channel?.Close?.Invoke(); } catch { }
        try { _readThread?.Join(500); } catch { }
        _readThread = null;
        _readCts?.Dispose();
        _readCts = null;
        _writeLock.Dispose();
    }
}
