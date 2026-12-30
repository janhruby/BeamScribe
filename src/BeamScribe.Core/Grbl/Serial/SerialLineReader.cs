using System.IO.Ports;
using System.Text;

namespace BeamScribe.Core.Grbl;

internal static class SerialLineReader
{
    public static void ReadLoop(
        SerialPort sp,
        CancellationToken ct,
        int maxIncomingLineLength,
        Action<string> onLineReceived,
        Action<string> onErrorOccurred,
        Action onExited)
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
                                onLineReceived(line);
                            }
                        }
                        else if (c != '\r')
                        {
                            if (discardingOversizedLine) continue;
                            if (sb.Length >= maxIncomingLineLength)
                            {
                                sb.Clear();
                                discardingOversizedLine = true;
                                onErrorOccurred($"Serial line exceeded maximum length ({maxIncomingLineLength} chars) and was discarded.");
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
                        onErrorOccurred($"Serial read error: {ex.Message}");
                    }
                    break;
                }
            }
        }
        finally
        {
            onExited();
        }
    }
}
