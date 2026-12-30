using BeamScribe.Core.Grbl;

namespace BeamScribe.Core.Tests;

public sealed class SingleWaiterSignalTests
{
    [Fact]
    public async Task WaitAsync_CompletesWithTrue_WhenSignaled()
    {
        var signal = new SingleWaiterSignal();

        ValueTask<bool> waitTask = signal.WaitAsync();
        Assert.False(waitTask.IsCompleted);

        signal.Signal();

        bool result = await waitTask.AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(result);
    }

    [Fact]
    public async Task Signal_CalledBeforeWaitOrMultipleTimes_IsNoOp()
    {
        var signal = new SingleWaiterSignal();

        // Signaling when no waiter is registered should be a safe no-op.
        signal.Signal();
        signal.Signal();

        ValueTask<bool> waitTask = signal.WaitAsync();
        Assert.False(waitTask.IsCompleted);

        // Duplicate Signal calls after the waiter is registered must not throw.
        signal.Signal();
        signal.Signal();

        bool result = await waitTask.AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(result);
    }

    [Fact]
    public async Task Reset_ClearsWaitingState_AndSupportsSubsequentWaitAndSignal()
    {
        var signal = new SingleWaiterSignal();

        _ = signal.WaitAsync();
        signal.Reset();

        // Signal after Reset should be a no-op since Reset cleared the waiting flag.
        signal.Signal();

        ValueTask<bool> secondWait = signal.WaitAsync();
        Assert.False(secondWait.IsCompleted);

        signal.Signal();

        bool result = await secondWait.AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(result);
    }

    [Fact]
    public async Task WaitAsync_CanBeReusedAcrossMultipleCycles()
    {
        var signal = new SingleWaiterSignal();

        for (int i = 0; i < 5; i++)
        {
            ValueTask<bool> waitTask = signal.WaitAsync();
            Assert.False(waitTask.IsCompleted);

            signal.Signal();

            bool result = await waitTask.AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.True(result);
        }
    }
}
