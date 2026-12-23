using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using BeamScribe.Core.Grbl;
using Xunit;

namespace BeamScribe.Core.Tests;

public class GrblConcurrencyAndEmergencyStopTests
{
    [Fact]
    public async Task PollTimer_InterlockedGuard_PreventsOverlappingStatusPollsDuringSlowWrite()
    {
        using var firstPollEntered = new ManualResetEventSlim(false);
        using var releaseFirstPoll = new ManualResetEventSlim(false);
        using var secondPollEntered = new ManualResetEventSlim(false);

        int activePolls = 0;
        int maxConcurrentPolls = 0;
        int totalPolls = 0;

        var slowTransport = new MockGrblTransport
        {
            OnRealtimeByte = b =>
            {
                if (b != (byte)'?') return;

                int current = Interlocked.Increment(ref activePolls);
                int observedMax;
                do
                {
                    observedMax = Volatile.Read(ref maxConcurrentPolls);
                    if (current <= observedMax) break;
                }
                while (Interlocked.CompareExchange(ref maxConcurrentPolls, current, observedMax) != observedMax);

                int count = Interlocked.Increment(ref totalPolls);
                try
                {
                    if (count == 1)
                    {
                        firstPollEntered.Set();
                        releaseFirstPoll.Wait(TimeSpan.FromSeconds(5));
                    }
                    else if (count == 2)
                    {
                        secondPollEntered.Set();
                    }
                }
                finally
                {
                    Interlocked.Decrement(ref activePolls);
                }
            }
        };

        using var grbl = new GrblController(transportFactory: _ => slowTransport);
        await grbl.ConnectAsync(
            "COM1",
            115200,
            new GrblConnectionOptions(StatusPollIntervalMs: 100));

        Assert.True(firstPollEntered.Wait(TimeSpan.FromSeconds(3)), "Expected first status poll to start.");

        // Wait across multiple 100ms timer periods while first poll is still blocked.
        await Task.Delay(350);

        Assert.Equal(1, Volatile.Read(ref maxConcurrentPolls));
        Assert.Equal(1, Volatile.Read(ref totalPolls));

        // Release first poll and confirm guard resets in finally so subsequent polls resume.
        releaseFirstPoll.Set();
        Assert.True(secondPollEntered.Wait(TimeSpan.FromSeconds(3)), "Expected polling to resume after slow poll completed.");
        Assert.Equal(1, Volatile.Read(ref maxConcurrentPolls));

        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task EmergencyStopAsync_DoesNotBlockCallerThread_AndRaisesAlertWhenDeliveryFails()
    {
        using var estopStarted = new ManualResetEventSlim(false);
        using var releaseEstop = new ManualResetEventSlim(false);
        int estopThreadId = -1;
        var alerts = new ConcurrentQueue<string>();

        var blockedTransport = new MockGrblTransport
        {
            OnRealtimeByte = b =>
            {
                if (b != 0x18) return;
                estopThreadId = Environment.CurrentManagedThreadId;
                estopStarted.Set();
                releaseEstop.Wait(TimeSpan.FromSeconds(5));
                throw new TimeoutException("Simulated serial write lock timeout during 0x18.");
            }
        };

        using var grbl = new GrblController(transportFactory: _ => blockedTransport);
        grbl.AlarmOrErrorReceived += msg => alerts.Enqueue(msg);
        await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 0));

        int callerThreadId = Environment.CurrentManagedThreadId;

        // Calling EmergencyStopAsync must return immediately without blocking caller thread.
        Task estopTask = grbl.EmergencyStopAsync();
        Assert.False(estopTask.IsCompleted);

        Assert.True(estopStarted.Wait(TimeSpan.FromSeconds(3)), "Expected emergency stop to run on a background thread.");
        Assert.NotEqual(callerThreadId, estopThreadId);

        releaseEstop.Set();
        await estopTask;

        Assert.Contains(alerts, a => a.Contains("Emergency stop failed", StringComparison.OrdinalIgnoreCase));
        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task EmergencyStopAsync_WhenPriorityBypassReportsErrorOccurred_RaisesAlertWithoutBlocking()
    {
        using var estopEntered = new ManualResetEventSlim(false);
        using var releaseEstop = new ManualResetEventSlim(false);
        var alerts = new ConcurrentQueue<string>();

        var transport = new PriorityBypassMockTransport(estopEntered, releaseEstop);
        using var grbl = new GrblController(transportFactory: _ => transport);
        grbl.AlarmOrErrorReceived += msg => alerts.Enqueue(msg);
        await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 0));

        Task estopTask = grbl.EmergencyStopAsync();
        Assert.False(estopTask.IsCompleted);
        Assert.True(estopEntered.Wait(TimeSpan.FromSeconds(3)));

        releaseEstop.Set();
        await estopTask;

        Assert.Contains(alerts, a => a.Contains("0x18", StringComparison.OrdinalIgnoreCase));
        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task SerialGrblTransport_ConnectAsync_HonorsPreCanceledToken()
    {
        using var transport = new SerialGrblTransport();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => transport.ConnectAsync("NON_EXISTENT_PORT_XYZ", 115200, cts.Token));
    }

    [Fact]
    public async Task SerialGrblTransport_SendEmergencyStopAsync_WhenDisconnected_ReportsErrorOffCallerThread()
    {
        using var transport = new SerialGrblTransport();
        string? reportedError = null;
        int errorThreadId = -1;
        transport.ErrorOccurred += msg =>
        {
            errorThreadId = Environment.CurrentManagedThreadId;
            reportedError = msg;
        };

        await transport.SendEmergencyStopAsync();

        Assert.NotNull(reportedError);
        Assert.Contains("0x18", reportedError, StringComparison.OrdinalIgnoreCase);
        Assert.True(errorThreadId > 0);
    }

    private sealed class MockGrblTransport : IGrblTransport
    {
        public bool IsConnected { get; private set; }
        public string PortName { get; private set; } = string.Empty;
        public Action<byte>? OnRealtimeByte { get; set; }

#pragma warning disable CS0067
        public event Action<string>? LineReceived;
        public event Action<string>? ErrorOccurred;
#pragma warning restore CS0067

        public Task ConnectAsync(string port, int baudRate, CancellationToken ct = default)
        {
            IsConnected = true;
            PortName = port;
            return Task.CompletedTask;
        }

        public Task DisconnectAsync()
        {
            IsConnected = false;
            return Task.CompletedTask;
        }

        public Task SendLineAsync(string line, CancellationToken ct = default) => Task.CompletedTask;
        public void SendRealtimeByte(byte value) => OnRealtimeByte?.Invoke(value);
        public void Dispose() => IsConnected = false;
    }

    private sealed class PriorityBypassMockTransport : IGrblTransport
    {
        private readonly ManualResetEventSlim _estopEntered;
        private readonly ManualResetEventSlim _releaseEstop;

        public PriorityBypassMockTransport(ManualResetEventSlim estopEntered, ManualResetEventSlim releaseEstop)
        {
            _estopEntered = estopEntered;
            _releaseEstop = releaseEstop;
        }

        public bool IsConnected { get; private set; }
        public string PortName { get; private set; } = string.Empty;

#pragma warning disable CS0067
        public event Action<string>? LineReceived;
#pragma warning restore CS0067
        public event Action<string>? ErrorOccurred;

        public Task ConnectAsync(string port, int baudRate, CancellationToken ct = default)
        {
            IsConnected = true;
            PortName = port;
            return Task.CompletedTask;
        }

        public Task DisconnectAsync()
        {
            IsConnected = false;
            return Task.CompletedTask;
        }

        public Task SendLineAsync(string line, CancellationToken ct = default) => Task.CompletedTask;
        public void SendRealtimeByte(byte value) { }

        public Task SendEmergencyStopAsync(CancellationToken ct = default)
        {
            return Task.Run(() =>
            {
                _estopEntered.Set();
                _releaseEstop.Wait(TimeSpan.FromSeconds(5));
                ErrorOccurred?.Invoke("Serial emergency stop (0x18) failed: Timed out waiting for serial write lock.");
            }, ct);
        }

        public void Dispose() => IsConnected = false;
    }
}
