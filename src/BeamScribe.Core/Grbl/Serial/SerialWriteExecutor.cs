using System.Text;

namespace BeamScribe.Core.Grbl;

internal static class SerialWriteExecutor
{
    private static readonly byte[][] s_singleByteBuffers = CreateSingleByteBuffers();

    public static ReadOnlyMemory<byte> GetSingleByteBuffer(byte value) => s_singleByteBuffers[value];

    public static int EncodeLine(string sanitized, string lineEnding, ref byte[] buffer)
    {
        int maxBytes = Encoding.ASCII.GetMaxByteCount(sanitized.Length + lineEnding.Length);
        if (buffer.Length < maxBytes)
        {
            buffer = new byte[Math.Max(maxBytes, buffer.Length * 2)];
        }

        int byteCount = Encoding.ASCII.GetBytes(sanitized, buffer);
        byteCount += Encoding.ASCII.GetBytes(lineEnding, buffer.AsSpan(byteCount));
        return byteCount;
    }

    public static async ValueTask WriteWithAbortAsync(
        SerialWriteChannel channel,
        ReadOnlyMemory<byte> payload,
        CancellationToken writeToken)
    {
        using CancellationTokenRegistration cancelReg = writeToken.UnsafeRegister(
            static state => SafeDiscardOutBuffer((SerialWriteChannel)state!),
            channel);

        Stream stream = channel.GetBaseStream();
        await stream.WriteAsync(payload, writeToken).ConfigureAwait(false);
    }

    public static void CancelDetachedWriteCts(ReusableWriteCts ctsToCancel)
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

    public static void CancelQueuedLineRequests(List<LineWriteRequest> requests)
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

    public static void SafeDiscardOutBuffer(SerialWriteChannel channel)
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

    private static byte[][] CreateSingleByteBuffers()
    {
        var buffers = new byte[256][];
        for (int i = 0; i < 256; i++)
        {
            buffers[i] = [(byte)i];
        }
        return buffers;
    }
}
