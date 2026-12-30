using System.IO.Ports;
using System.Text;

namespace BeamScribe.Core.Grbl;

public sealed class SerialGrblTransport : IGrblTransport
{
    public const string VirtualPortName = "[Virtual GRBL Simulator]";
    public const int MaxIncomingLineLength = 4096;

    internal const int WriteTimeoutMs = 2000;

    private readonly SerialWriteScheduler _scheduler;
    private readonly int _writeTimeoutMs;

    private SerialPort? _port;
    private SerialWriteChannel? _writeChannel;
    private CancellationTokenSource? _readCts;
    private Thread? _readThread;
    private volatile bool _isReadLoopAlive;
    private volatile bool _disposed;

    public SerialGrblTransport()
    {
        _writeTimeoutMs = WriteTimeoutMs;
        _scheduler = new SerialWriteScheduler(
            _writeTimeoutMs,
            () => _writeChannel,
            IsChannelConnected,
            msg => ErrorOccurred?.Invoke(msg));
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
        _scheduler = new SerialWriteScheduler(
            _writeTimeoutMs,
            () => _writeChannel,
            IsChannelConnected,
            msg => ErrorOccurred?.Invoke(msg));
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

    public static List<string> GetAvailablePorts() => SerialPortDiscovery.GetAvailablePorts();

    public static string? ResolveAutoConnectPort(IReadOnlyList<string> availablePorts, string? lastComPort) =>
        SerialPortDiscovery.ResolveAutoConnectPort(availablePorts, lastComPort);

    public Task ConnectAsync(string port, int baudRate, CancellationToken ct = default)
        => ConnectAsync(port, baudRate, options: null, ct);

    public async Task ConnectAsync(string port, int baudRate, GrblConnectionOptions? options, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsConnected) throw new InvalidOperationException("Already connected.");
        ct.ThrowIfCancellationRequested();

        var opts = options ?? new GrblConnectionOptions();
        _scheduler.SetLineEnding(opts.UseCrLfLineEndings ? "\r\n" : "\n");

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
        _scheduler.StartAfterConnect();

        var token = _readCts.Token;
        _readThread = new Thread(() => SerialLineReader.ReadLoop(
            sp,
            token,
            MaxIncomingLineLength,
            line => LineReceived?.Invoke(line),
            err => ErrorOccurred?.Invoke(err),
            () => _isReadLoopAlive = false))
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

        Task? writerTask = _scheduler.StopWriterAndDrainQueues(disposing: false);

        if (cts != null)
        {
            try { await cts.CancelAsync().ConfigureAwait(false); }
            catch (ObjectDisposedException) { }
        }

        if (port != null)
        {
            try { if (port.IsOpen) port.Close(); } catch { }
            port.Dispose();
        }
        else if (channel?.Close != null)
        {
            try { channel.Close(); } catch { }
        }

        if (writerTask != null)
        {
            try { await writerTask.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false); }
            catch { }
            _scheduler.OnWriterTaskCompleted(writerTask);
        }

        if (thread != null && thread.IsAlive)
        {
            await Task.Run(() => thread.Join(1000)).ConfigureAwait(false);
        }

        cts?.Dispose();
    }

    public Task SendLineAsync(string line, CancellationToken ct = default)
    {
        if (!IsChannelConnected(_writeChannel))
        {
            return Task.FromException(new InvalidOperationException("Serial port is not connected."));
        }

        string sanitized = line.TrimEnd('\r', '\n');
        if (sanitized.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0)
        {
            return Task.FromException(new ArgumentException("Serial line cannot contain embedded line breaks or null characters.", nameof(line)));
        }

        if (_disposed) return Task.FromException(new ObjectDisposedException(nameof(SerialGrblTransport)));
        if (ct.IsCancellationRequested) return Task.FromCanceled(ct);

        return _scheduler.EnqueueLineAsync(sanitized, ct);
    }

    public Task SendEmergencyStopAsync(CancellationToken ct = default) =>
        ct.IsCancellationRequested ? Task.FromCanceled(ct) : _scheduler.EnqueueEmergencyStopAsync(ct);

    public void SendRealtimeByte(byte value) => _scheduler.EnqueueRealtimeByte(value);

    internal void CancelPendingWrites(bool disposing = false) => _scheduler.CancelPendingWrites(disposing);

    private bool IsChannelConnected(SerialWriteChannel? channel)
    {
        if (channel is null || !_isReadLoopAlive) return false;
        try { return channel.IsOpen(); }
        catch (ObjectDisposedException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    public void Dispose()
    {
        _disposed = true;
        _isReadLoopAlive = false;
        _scheduler.MarkDisposed();
        var channel = _writeChannel;
        _writeChannel = null;
        _scheduler.StopWriterAndDrainQueues(disposing: true);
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
