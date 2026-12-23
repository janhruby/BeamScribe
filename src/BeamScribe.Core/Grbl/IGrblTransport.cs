using System;
using System.Threading;
using System.Threading.Tasks;

namespace BeamScribe.Core.Grbl;

public interface IGrblTransport : IDisposable
{
    bool IsConnected { get; }
    string PortName { get; }

    event Action<string>? LineReceived;
    event Action<string>? ErrorOccurred;

    Task ConnectAsync(string port, int baudRate, CancellationToken ct = default);
    Task ConnectAsync(string port, int baudRate, GrblConnectionOptions? options, CancellationToken ct = default)
        => ConnectAsync(port, baudRate, ct);
    Task DisconnectAsync();
    Task SendLineAsync(string line, CancellationToken ct = default);
    void SendRealtimeByte(byte value);
    Task SendEmergencyStopAsync(CancellationToken ct = default)
        => Task.Run(() => SendRealtimeByte(0x18), ct);
}
