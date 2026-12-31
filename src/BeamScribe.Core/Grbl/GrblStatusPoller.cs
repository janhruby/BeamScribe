namespace BeamScribe.Core.Grbl;

internal sealed class GrblStatusPoller(
    TimeProvider timeProvider,
    Func<IGrblTransport?> getTransport,
    Func<bool> shouldPollNow)
{
    private ITimer? _pollTimer;
    private int _pollInFlight;
    private volatile bool _disposed;

    public void Configure(int intervalMs)
    {
        var previousTimer = Interlocked.Exchange(ref _pollTimer, null);
        previousTimer?.Dispose();

        if (_disposed || intervalMs <= 0) return;

        TimeSpan interval = TimeSpan.FromMilliseconds(intervalMs);
        _pollTimer = timeProvider.CreateTimer(
            static state => ((GrblStatusPoller)state!).OnTick(),
            this,
            dueTime: interval,
            period: interval);
    }

    public void SendPollNow()
    {
        if (_disposed) return;
        var transport = getTransport();
        if (transport is not { IsConnected: true }) return;
        if (Interlocked.CompareExchange(ref _pollInFlight, 1, 0) != 0) return;
        try
        {
            transport.SendRealtimeByte((byte)'?');
        }
        catch
        {
        }
        finally
        {
            Interlocked.Exchange(ref _pollInFlight, 0);
        }
    }

    public async Task StopAsync()
    {
        var pollTimer = Interlocked.Exchange(ref _pollTimer, null);
        if (pollTimer != null)
        {
            await pollTimer.DisposeAsync().ConfigureAwait(false);
        }
        Interlocked.Exchange(ref _pollInFlight, 0);
    }

    public void Dispose()
    {
        _disposed = true;
        Interlocked.Exchange(ref _pollTimer, null)?.Dispose();
        Interlocked.Exchange(ref _pollInFlight, 0);
    }

    private void OnTick()
    {
        if (_disposed || !shouldPollNow()) return;
        SendPollNow();
    }
}
