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
    private Task? _readTask;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private string _lineEnding = "\n";

    public bool IsConnected => _port is { IsOpen: true };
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
            ReadTimeout = SerialPort.InfiniteTimeout,
            WriteTimeout = 2000
        };

        sp.Open();
        _port = sp;
        PortName = port;
        _readCts = new CancellationTokenSource();
        _readTask = Task.Run(() => ReadLoopAsync(_readCts.Token));
        return Task.CompletedTask;
    }

    public async Task DisconnectAsync()
    {
        _readCts?.Cancel();
        if (_port != null)
        {
            try
            {
                if (_port.IsOpen) _port.Close();
            }
            catch { }
            _port.Dispose();
            _port = null;
        }

        if (_readTask != null)
        {
            try { await _readTask.ConfigureAwait(false); } catch { }
            _readTask = null;
        }

        _readCts?.Dispose();
        _readCts = null;
        PortName = string.Empty;
    }

    public async Task SendLineAsync(string line, CancellationToken ct = default)
    {
        var sp = _port ?? throw new InvalidOperationException("Serial port is not connected.");
        string sanitized = line.TrimEnd('\r', '\n');
        if (sanitized.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0)
        {
            throw new ArgumentException("Serial line cannot contain embedded line breaks or null characters.", nameof(line));
        }

        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            byte[] bytes = Encoding.ASCII.GetBytes(sanitized + _lineEnding);
            await sp.BaseStream.WriteAsync(bytes, ct).ConfigureAwait(false);
            await sp.BaseStream.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public void SendRealtimeByte(byte value)
    {
        var sp = _port;
        if (sp is not { IsOpen: true }) return;
        if (!_writeLock.Wait(500)) return;
        try
        {
            if (sp is not { IsOpen: true }) return;
            byte[] buf = { value };
            sp.BaseStream.Write(buf, 0, 1);
            sp.BaseStream.Flush();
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

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        var sp = _port;
        if (sp == null) return;

        var buffer = new byte[1024];
        var sb = new StringBuilder();
        bool discardingOversizedLine = false;

        while (!ct.IsCancellationRequested && sp.IsOpen)
        {
            try
            {
                int read = await sp.BaseStream.ReadAsync(buffer, ct).ConfigureAwait(false);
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

    public void Dispose()
    {
        _readCts?.Cancel();
        try { _port?.Close(); } catch { }
        _port?.Dispose();
        _readCts?.Dispose();
        _readCts = null;
        _writeLock.Dispose();
    }
}
