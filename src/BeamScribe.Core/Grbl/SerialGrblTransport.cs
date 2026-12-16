using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BeamScribe.Core.Grbl;

public sealed class SerialGrblTransport : IGrblTransport
{
    public const string VirtualPortName = "[Virtual GRBL Simulator]";
    public const int MaxIncomingLineLength = 4096;

    private SerialPort? _port;
    private CancellationTokenSource? _readCts;
    private Thread? _readThread;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private string _lineEnding = "\n";
    private volatile bool _isReadLoopAlive;

    public bool IsConnected => _port is { IsOpen: true } && _isReadLoopAlive;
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

    public Task ConnectAsync(string port, int baudRate, GrblConnectionOptions? options, CancellationToken ct = default)
    {
        if (IsConnected) throw new InvalidOperationException("Already connected.");

        var opts = options ?? new GrblConnectionOptions();
        _lineEnding = opts.UseCrLfLineEndings ? "\r\n" : "\n";

        var sp = new SerialPort(port, baudRate, Parity.None, 8, StopBits.One)
        {
            NewLine = "\n",
            Encoding = Encoding.ASCII,
            DtrEnable = opts.DtrEnable,
            RtsEnable = opts.RtsEnable,
            ReadTimeout = 100,
            WriteTimeout = 2000
        };

        sp.Open();
        _port = sp;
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
        return Task.CompletedTask;
    }

    public async Task DisconnectAsync()
    {
        var port = _port;
        var thread = _readThread;
        var cts = _readCts;

        _isReadLoopAlive = false;
        _port = null;
        _readThread = null;
        _readCts = null;
        PortName = string.Empty;

        cts?.Cancel();

        if (port != null)
        {
            try
            {
                if (port.IsOpen) port.Close();
            }
            catch { }
            port.Dispose();
        }

        if (thread != null && thread.IsAlive)
        {
            await Task.Run(() => thread.Join(1000)).ConfigureAwait(false);
        }

        cts?.Dispose();
    }

    public async Task SendLineAsync(string line, CancellationToken ct = default)
    {
        var sp = _port;
        if (sp is not { IsOpen: true } || !_isReadLoopAlive)
        {
            throw new InvalidOperationException("Serial port is not connected.");
        }

        string sanitized = line.TrimEnd('\r', '\n');
        if (sanitized.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0)
        {
            throw new ArgumentException("Serial line cannot contain embedded line breaks or null characters.", nameof(line));
        }

        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (sp is not { IsOpen: true } || !_isReadLoopAlive)
            {
                throw new InvalidOperationException("Serial port is not connected.");
            }

            byte[] bytes = Encoding.ASCII.GetBytes(sanitized + _lineEnding);
            sp.Write(bytes, 0, bytes.Length);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public void SendRealtimeByte(byte value)
    {
        var sp = _port;
        if (sp is not { IsOpen: true } || !_isReadLoopAlive) return;
        if (!_writeLock.Wait(500)) return;
        try
        {
            if (sp is not { IsOpen: true } || !_isReadLoopAlive) return;
            byte[] buf = { value };
            sp.Write(buf, 0, 1);
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke($"Serial realtime write failed: {ex.Message}");
        }
        finally
        {
            _writeLock.Release();
        }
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
        _isReadLoopAlive = false;
        _readCts?.Cancel();
        try { _port?.Close(); } catch { }
        _port?.Dispose();
        _port = null;
        try { _readThread?.Join(500); } catch { }
        _readThread = null;
        _readCts?.Dispose();
        _readCts = null;
        _writeLock.Dispose();
    }
}
