using System.IO.Ports;

namespace BeamScribe.Core.Grbl;

internal static class SerialPortDiscovery
{
    public static List<string> GetAvailablePorts()
    {
        var ports = new List<string> { SerialGrblTransport.VirtualPortName };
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
                        !string.Equals(p, SerialGrblTransport.VirtualPortName, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (realPorts.Count == 0) return null;

        if (!string.IsNullOrWhiteSpace(lastComPort) &&
            !string.Equals(lastComPort, SerialGrblTransport.VirtualPortName, StringComparison.OrdinalIgnoreCase))
        {
            var exact = realPorts.FirstOrDefault(p => string.Equals(p, lastComPort, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;
        }

        return realPorts.Count == 1 ? realPorts[0] : null;
    }
}
