using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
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
        var firstPollEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondPollEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseFirstPoll = new ManualResetEventSlim(false);
        var timeProvider = new ManualPollTimeProvider();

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
                        firstPollEntered.TrySetResult();
                        releaseFirstPoll.Wait(TimeSpan.FromSeconds(5));
                    }
                    else if (count == 2)
                    {
                        secondPollEntered.TrySetResult();
                    }
                }
                finally
                {
                    Interlocked.Decrement(ref activePolls);
                }
            }
        };

        using var grbl = new GrblController(
            simSpeedMultiplier: 1.0,
            transportFactory: _ => slowTransport,
            timeProvider: timeProvider);
        await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 100), TestContext.Current.CancellationToken);

        ManualPollTimer pollTimer = Assert.IsType<ManualPollTimer>(timeProvider.LastTimer);
        Assert.Equal(TimeSpan.FromMilliseconds(100), pollTimer.DueTime);
        Assert.Equal(TimeSpan.FromMilliseconds(100), pollTimer.Period);

        Task firstTickTask = Task.Factory.StartNew(
            pollTimer.Fire,
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        try
        {
            await firstPollEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            // Fire overlapping ticks synchronously while the first poll is blocked.
            pollTimer.Fire();
            pollTimer.Fire();
            pollTimer.Fire();

            Assert.Equal(1, Volatile.Read(ref maxConcurrentPolls));
            Assert.Equal(1, Volatile.Read(ref totalPolls));
        }
        finally
        {
            releaseFirstPoll.Set();
        }

        await firstTickTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        // Confirm guard resets in finally so subsequent polls resume.
        pollTimer.Fire();
        await secondPollEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(2, Volatile.Read(ref totalPolls));
        Assert.Equal(1, Volatile.Read(ref maxConcurrentPolls));

        await grbl.DisconnectAsync();
        Assert.True(pollTimer.IsDisposed);
    }

    [Fact]
    public async Task EmergencyStopAsync_DoesNotBlockCallerThread_AndRaisesAlertWhenDeliveryFails()
    {
        var estopStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseEstop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int estopThreadId = -1;
        bool estopRanOnThreadPool = false;
        var alerts = new ConcurrentQueue<string>();

        var blockedTransport = new MockGrblTransport
        {
            OnRealtimeByte = b =>
            {
                if (b != 0x18) return;
                Volatile.Write(ref estopThreadId, Environment.CurrentManagedThreadId);
                Volatile.Write(ref estopRanOnThreadPool, Thread.CurrentThread.IsThreadPoolThread);
                estopStarted.TrySetResult();
                releaseEstop.Task.Wait(TimeSpan.FromSeconds(10));
                throw new TimeoutException("Simulated serial write lock timeout during 0x18.");
            }
        };

        using var grbl = new GrblController(transportFactory: _ => blockedTransport);
        grbl.AlarmOrErrorReceived += msg => alerts.Enqueue(msg);
        await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

        // Invoke from a dedicated non-ThreadPool thread so callerThreadId cannot collide with a reused worker.
        int callerThreadId = -1;
        bool callerWasThreadPoolThread = true;
        Task estopTask = await Task.Factory.StartNew(
            () =>
            {
                Volatile.Write(ref callerThreadId, Environment.CurrentManagedThreadId);
                Volatile.Write(ref callerWasThreadPoolThread, Thread.CurrentThread.IsThreadPoolThread);
                return grbl.EmergencyStopAsync();
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        try
        {
            Assert.False(callerWasThreadPoolThread);
            Assert.False(estopTask.IsCompleted);
            await estopStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.True(Volatile.Read(ref estopRanOnThreadPool), "Expected emergency stop to run on a ThreadPool worker.");
            Assert.NotEqual(Volatile.Read(ref callerThreadId), Volatile.Read(ref estopThreadId));
        }
        finally
        {
            releaseEstop.TrySetResult();
        }

        await estopTask.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Contains(alerts, a => a.Contains("Emergency stop failed", StringComparison.OrdinalIgnoreCase));
        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task EmergencyStopAsync_WhenPriorityBypassReportsErrorOccurred_RaisesAlertWithoutBlocking()
    {
        var estopEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseEstop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var alerts = new ConcurrentQueue<string>();

        var transport = new PriorityBypassMockTransport(estopEntered, releaseEstop);
        using var grbl = new GrblController(transportFactory: _ => transport);
        grbl.AlarmOrErrorReceived += msg => alerts.Enqueue(msg);
        await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

        Task estopTask = grbl.EmergencyStopAsync();
        try
        {
            Assert.False(estopTask.IsCompleted);
            await estopEntered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }
        finally
        {
            releaseEstop.TrySetResult();
        }

        await estopTask.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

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

        await transport.SendEmergencyStopAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(reportedError);
        Assert.Contains("0x18", reportedError, StringComparison.OrdinalIgnoreCase);
        Assert.True(errorThreadId > 0);
    }

    [Fact]
    public async Task SerialGrblTransport_SendLineAsync_WritesAsynchronouslyWithoutBlockingCallerThread()
    {
        using var stream = new ControlledAsyncWriteStream(stallNextWrite: true);
        using var transport = new SerialGrblTransport(
            streamProvider: () => stream,
            discardOutBuffer: stream.AbortActiveWrite);

        Task sendTask = transport.SendLineAsync("G0 X10 Y20", TestContext.Current.CancellationToken);
        Assert.False(sendTask.IsCompleted);

        await stream.WaitForWriteStartAsync(TimeSpan.FromSeconds(3));
        Assert.False(sendTask.IsCompleted);

        stream.CompleteActiveWrite();
        await sendTask;

        Assert.Equal("G0 X10 Y20\n", Encoding.ASCII.GetString(stream.WrittenBytes));
    }

    [Fact]
    public async Task SerialGrblTransport_SendLineAsync_MidFlightCancelPendingWrites_AbortsViaDiscardOutBufferAndReleasesLock()
    {
        using var stream = new ControlledAsyncWriteStream(stallNextWrite: true, ignoreCancellationToken: true);
        int discardCalls = 0;
        using var transport = new SerialGrblTransport(
            streamProvider: () => stream,
            discardOutBuffer: () =>
            {
                Interlocked.Increment(ref discardCalls);
                stream.AbortActiveWrite();
            });

        Task sendTask = transport.SendLineAsync("G1 X50 F500", TestContext.Current.CancellationToken);
        await stream.WaitForWriteStartAsync(TimeSpan.FromSeconds(3));

        transport.CancelPendingWrites();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sendTask);
        Assert.True(Volatile.Read(ref discardCalls) >= 1, "Expected DiscardOutBuffer to be called to abort stalled write.");

        // Confirm _writeLock was released and subsequent writes succeed.
        stream.StallNextWrite = false;
        await transport.SendLineAsync("G0 X0", TestContext.Current.CancellationToken);
        Assert.Equal("G0 X0\n", Encoding.ASCII.GetString(stream.WrittenBytes));
    }

    [Fact]
    public async Task SerialGrblTransport_SendEmergencyStopAsync_AbortsStalledLineWriteAndDelivers0x18Promptly()
    {
        using var stream = new ControlledAsyncWriteStream(stallNextWrite: true, ignoreCancellationToken: true);
        int discardCalls = 0;
        var errors = new ConcurrentQueue<string>();

        using var transport = new SerialGrblTransport(
            streamProvider: () => stream,
            discardOutBuffer: () =>
            {
                Interlocked.Increment(ref discardCalls);
                stream.StallNextWrite = false;
                stream.AbortActiveWrite();
            },
            writeTimeoutMs: 5_000);
        transport.ErrorOccurred += errors.Enqueue;

        Task stalledLineTask = transport.SendLineAsync("G1 X100 Y100 F1000", TestContext.Current.CancellationToken);
        await stream.WaitForWriteStartAsync(TimeSpan.FromSeconds(5));

        var sw = Stopwatch.StartNew();
        Task estopTask = transport.SendEmergencyStopAsync(TestContext.Current.CancellationToken);
        Assert.True(Volatile.Read(ref discardCalls) >= 1, "Expected DiscardOutBuffer to abort in-flight line write immediately.");
        await estopTask.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        sw.Stop();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stalledLineTask);

        Assert.Empty(errors);
        Assert.Contains((byte)0x18, stream.WrittenBytes);
        Assert.True(
            sw.Elapsed < TimeSpan.FromMilliseconds(2_000),
            $"Expected SendEmergencyStopAsync to abort the stalled line write and deliver 0x18 well before the 5000 ms write timeout, took {sw.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public async Task SerialGrblTransport_SendLineAsync_WhenWriteTimesOut_TranslatesToTimeoutExceptionAndReleasesLock()
    {
        using var stream = new ControlledAsyncWriteStream(stallNextWrite: true, ignoreCancellationToken: true);
        int discardCalls = 0;

        using var transport = new SerialGrblTransport(
            streamProvider: () => stream,
            discardOutBuffer: () =>
            {
                Interlocked.Increment(ref discardCalls);
                stream.AbortActiveWrite();
            },
            writeTimeoutMs: 120);

        await Assert.ThrowsAsync<TimeoutException>(() => transport.SendLineAsync("G1 X25", TestContext.Current.CancellationToken));
        Assert.True(Volatile.Read(ref discardCalls) >= 1, "Expected DiscardOutBuffer to be called on write timeout.");

        // Confirm _writeLock was released and subsequent writes succeed.
        stream.StallNextWrite = false;
        await transport.SendLineAsync("G0 X0", TestContext.Current.CancellationToken);
        Assert.Equal("G0 X0\n", Encoding.ASCII.GetString(stream.WrittenBytes));
    }

    [Fact]
    public async Task SerialGrblTransport_SendLineAsync_WhenCallerCancelsMidFlight_ThrowsOperationCanceledExceptionWithCallerToken()
    {
        using var stream = new ControlledAsyncWriteStream(stallNextWrite: true, ignoreCancellationToken: true);
        int discardCalls = 0;
        using var transport = new SerialGrblTransport(
            streamProvider: () => stream,
            discardOutBuffer: () =>
            {
                Interlocked.Increment(ref discardCalls);
                stream.AbortActiveWrite();
            });
        using var cts = new CancellationTokenSource();

        Task sendTask = transport.SendLineAsync("G1 X10", cts.Token);
        await stream.WaitForWriteStartAsync(TimeSpan.FromSeconds(3));

        cts.Cancel();

        OperationCanceledException ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sendTask);
        Assert.Equal(cts.Token, ex.CancellationToken);
        Assert.True(Volatile.Read(ref discardCalls) >= 1);
    }

    [Fact]
    public async Task SerialGrblTransport_SendEmergencyStopAsync_WhenCallerCancelsMidFlight_ThrowsOperationCanceledExceptionWithCallerToken()
    {
        using var stream = new ControlledAsyncWriteStream(stallNextWrite: true, ignoreCancellationToken: true);
        int discardCalls = 0;
        var errors = new ConcurrentQueue<string>();
        using var transport = new SerialGrblTransport(
            streamProvider: () => stream,
            discardOutBuffer: () =>
            {
                Interlocked.Increment(ref discardCalls);
                stream.AbortActiveWrite();
            });
        transport.ErrorOccurred += errors.Enqueue;
        using var cts = new CancellationTokenSource();

        Task estopTask = transport.SendEmergencyStopAsync(cts.Token);
        await stream.WaitForWriteStartAsync(TimeSpan.FromSeconds(3));

        cts.Cancel();

        OperationCanceledException ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => estopTask);
        Assert.Equal(cts.Token, ex.CancellationToken);
        Assert.True(Volatile.Read(ref discardCalls) >= 1, "Expected DiscardOutBuffer to abort active emergency-stop write.");
        Assert.Empty(errors);

        // Confirm writer state was released and subsequent writes succeed.
        stream.StallNextWrite = false;
        await transport.SendLineAsync("G0 X0", TestContext.Current.CancellationToken);
        Assert.Equal("G0 X0\n", Encoding.ASCII.GetString(stream.WrittenBytes));
    }

    [Fact]
    public async Task SerialGrblTransport_SendEmergencyStopAsync_WhenCallerCancelsWhileQueued_CancelsWithoutPreemptingActiveEmergencyStop()
    {
        using var stream = new ControlledAsyncWriteStream(stallNextWrite: true, ignoreCancellationToken: true);
        int discardCalls = 0;
        var errors = new ConcurrentQueue<string>();
        using var transport = new SerialGrblTransport(
            streamProvider: () => stream,
            discardOutBuffer: () =>
            {
                Interlocked.Increment(ref discardCalls);
                stream.AbortActiveWrite();
            });
        transport.ErrorOccurred += errors.Enqueue;

        Task firstEstopTask = transport.SendEmergencyStopAsync(TestContext.Current.CancellationToken);
        await stream.WaitForWriteStartAsync(TimeSpan.FromSeconds(3));

        using var queuedCts = new CancellationTokenSource();
        Task queuedEstopTask = transport.SendEmergencyStopAsync(queuedCts.Token);

        // CancelPendingWrites(disposing: false) from the second emergency stop must not abort the active one.
        Assert.Equal(0, Volatile.Read(ref discardCalls));
        Assert.False(firstEstopTask.IsCompleted);

        queuedCts.Cancel();

        OperationCanceledException ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queuedEstopTask);
        Assert.Equal(queuedCts.Token, ex.CancellationToken);
        Assert.Equal(0, Volatile.Read(ref discardCalls));
        Assert.False(firstEstopTask.IsCompleted);

        stream.CompleteActiveWrite();
        await firstEstopTask;

        Assert.Equal([(byte)0x18], stream.WrittenBytes);
        Assert.Empty(errors);
    }

    [Fact]
    public async Task SerialGrblTransport_SendLineAsync_WhenStreamThrowsIOExceptionWithoutCancellation_PropagatesIOException()
    {
        using var stream = new ControlledAsyncWriteStream(stallNextWrite: false)
        {
            NextWriteException = new IOException("Simulated USB serial disconnect.")
        };
        using var transport = new SerialGrblTransport(
            streamProvider: () => stream,
            discardOutBuffer: stream.AbortActiveWrite);

        IOException ex = await Assert.ThrowsAsync<IOException>(() => transport.SendLineAsync("G0 X5", TestContext.Current.CancellationToken));
        Assert.Contains("Simulated USB serial disconnect", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SerialGrblTransport_ConcurrentDisconnectAndDisposeDuringStalledWrite_CancelCleanlyWithoutObjectDisposedLeak()
    {
        // Case 1: DisconnectAsync while write is stalled and DiscardOutBuffer encounters close race.
        using (var disconnectStream = new ControlledAsyncWriteStream(stallNextWrite: true, ignoreCancellationToken: true))
        {
            using var disconnectTransport = new SerialGrblTransport(
                streamProvider: () => disconnectStream,
                discardOutBuffer: () =>
                {
                    disconnectStream.AbortActiveWrite();
                    throw new InvalidOperationException("Port closed concurrently.");
                });

            Task sendTask = disconnectTransport.SendLineAsync("G1 X30", TestContext.Current.CancellationToken);
            await disconnectStream.WaitForWriteStartAsync(TimeSpan.FromSeconds(3));

            await disconnectTransport.DisconnectAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sendTask);
        }

        // Case 2: Dispose while write is stalled and _writeLock is disposed concurrently.
        using var disposeStream = new ControlledAsyncWriteStream(stallNextWrite: true, ignoreCancellationToken: true);
        var disposeTransport = new SerialGrblTransport(
            streamProvider: () => disposeStream,
            discardOutBuffer: () =>
            {
                disposeStream.AbortActiveWrite();
                throw new ObjectDisposedException("SerialPort");
            });

        Task disposedSendTask = disposeTransport.SendLineAsync("G1 X40", TestContext.Current.CancellationToken);
        await disposeStream.WaitForWriteStartAsync(TimeSpan.FromSeconds(3));

        disposeTransport.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => disposedSendTask);
    }

    [Fact]
    public async Task SerialGrblTransport_SendRealtimeByte_ReturnsImmediatelyCoalescesPollsPreservesControlOrderAndDeliversBetweenLines()
    {
        using var stream = new ControlledAsyncWriteStream(stallNextWrite: true);
        using var transport = new SerialGrblTransport(
            streamProvider: () => stream,
            discardOutBuffer: stream.AbortActiveWrite);

        Task line1Task = transport.SendLineAsync("G1 X10", TestContext.Current.CancellationToken);
        await stream.WaitForWriteStartAsync(TimeSpan.FromSeconds(3));

        // Enqueue a second line behind the stalled first line
        Task line2Task = transport.SendLineAsync("G1 X20", TestContext.Current.CancellationToken);

        // Enqueue redundant '?' polls and ordered realtime control bytes while WriteAsync is stalled.
        // None of these calls may block the caller thread.
        var sw = Stopwatch.StartNew();
        transport.SendRealtimeByte((byte)'?');
        transport.SendRealtimeByte((byte)'!');
        transport.SendRealtimeByte((byte)'?');
        transport.SendRealtimeByte((byte)'~');
        transport.SendRealtimeByte((byte)'?');
        transport.SendRealtimeByte(0x85);
        transport.SendRealtimeByte((byte)'?');
        sw.Stop();

        Assert.False(line1Task.IsCompleted);
        Assert.True(
            sw.Elapsed < TimeSpan.FromMilliseconds(500),
            $"Expected SendRealtimeByte calls to return immediately during stalled write, took {sw.ElapsedMilliseconds} ms.");

        // Release the stalled first write and let everything drain.
        stream.StallNextWrite = false;
        stream.CompleteActiveWrite();
        await Task.WhenAll(line1Task, line2Task);

        // Give writer loop a brief moment if any trailing byte is still completing (line2 runs after Lane 1, so Lane 1 is already written).
        byte[] written = stream.WrittenBytes;
        byte[] expected =
        [
            .. Encoding.ASCII.GetBytes("G1 X10\n"),
            (byte)'!',
            (byte)'~',
            0x85,
            (byte)'?',
            .. Encoding.ASCII.GetBytes("G1 X20\n")
        ];

        Assert.Equal(expected, written);
    }

    [Fact]
    public async Task SerialGrblTransport_SendRealtimeByte_StatusPoll_NeverStarvesDuringContinuousLineStreaming()
    {
        using var stream = new SignalingAsyncWriteStream();
        using var transport = new SerialGrblTransport(streamProvider: () => stream);

        using var cts = new CancellationTokenSource();
        int lineIndex = 0;
        Task[] streamingTasks =
        [
            Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    try
                    {
                        await transport.SendLineAsync($"G1 X{Interlocked.Increment(ref lineIndex)} Y0 F3000", cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }, TestContext.Current.CancellationToken),
            Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    try
                    {
                        await transport.SendLineAsync($"G1 X{Interlocked.Increment(ref lineIndex)} Y0 F3000", cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }, TestContext.Current.CancellationToken)
        ];

        await stream.WaitForLineWriteCountAsync(4, TimeSpan.FromSeconds(10));

        const int pollCount = 6;
        for (int i = 0; i < pollCount; i++)
        {
            int linesBeforePoll = stream.LineWriteCount;

            var sw = Stopwatch.StartNew();
            transport.SendRealtimeByte((byte)'?');
            sw.Stop();

            Assert.True(
                sw.Elapsed < TimeSpan.FromMilliseconds(500),
                $"Expected status poll #{i + 1} to return without blocking, took {sw.ElapsedMilliseconds} ms.");

            await stream.WaitForQuestionMarkCountAsync(i + 1, TimeSpan.FromSeconds(10));
            await stream.WaitForLineWriteCountAsync(linesBeforePoll + 2, TimeSpan.FromSeconds(10));
        }

        cts.Cancel();
        await Task.WhenAll(streamingTasks);

        Assert.Equal(pollCount, stream.QuestionMarkCount);
        Assert.True(stream.LineWriteCount >= pollCount * 2);
    }

    private sealed class ManualPollTimeProvider : TimeProvider
    {
        public ManualPollTimer? LastTimer { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualPollTimer(callback, state, dueTime, period);
            LastTimer = timer;
            return timer;
        }
    }

    private sealed class ManualPollTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) : ITimer
    {
        public TimeSpan DueTime { get; private set; } = dueTime;
        public TimeSpan Period { get; private set; } = period;
        public bool IsDisposed { get; private set; }

        public void Fire()
        {
            if (!IsDisposed)
            {
                callback(state);
            }
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (IsDisposed)
            {
                return false;
            }

            DueTime = dueTime;
            Period = period;
            return true;
        }

        public void Dispose() => IsDisposed = true;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class SignalingAsyncWriteStream : Stream
    {
        private readonly Lock _gate = new();
        private readonly List<(int Target, TaskCompletionSource Tcs)> _questionMarkWaiters = [];
        private readonly List<(int Target, TaskCompletionSource Tcs)> _lineWriteWaiters = [];
        private int _questionMarkCount;
        private int _lineWriteCount;

        public int QuestionMarkCount => Volatile.Read(ref _questionMarkCount);
        public int LineWriteCount => Volatile.Read(ref _lineWriteCount);

        public Task WaitForQuestionMarkCountAsync(int targetCount, TimeSpan timeout)
        {
            lock (_gate)
            {
                if (_questionMarkCount >= targetCount)
                {
                    return Task.CompletedTask;
                }

                var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _questionMarkWaiters.Add((targetCount, tcs));
                return tcs.Task.WaitAsync(timeout);
            }
        }

        public Task WaitForLineWriteCountAsync(int targetCount, TimeSpan timeout)
        {
            lock (_gate)
            {
                if (_lineWriteCount >= targetCount)
                {
                    return Task.CompletedTask;
                }

                var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _lineWriteWaiters.Add((targetCount, tcs));
                return tcs.Task.WaitAsync(timeout);
            }
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            bool isQuestionMark = buffer.Length == 1 && buffer.Span[0] == (byte)'?';
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();

            lock (_gate)
            {
                if (isQuestionMark)
                {
                    _questionMarkCount++;
                    SignalWaitersLocked(_questionMarkWaiters, _questionMarkCount);
                }
                else
                {
                    _lineWriteCount++;
                    SignalWaitersLocked(_lineWriteWaiters, _lineWriteCount);
                }
            }
        }

        private static void SignalWaitersLocked(List<(int Target, TaskCompletionSource Tcs)> waiters, int currentCount)
        {
            for (int i = waiters.Count - 1; i >= 0; i--)
            {
                if (currentCount >= waiters[i].Target)
                {
                    waiters[i].Tcs.TrySetResult();
                    waiters.RemoveAt(i);
                }
            }
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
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
        private readonly TaskCompletionSource _estopEntered;
        private readonly TaskCompletionSource _releaseEstop;

        public PriorityBypassMockTransport(TaskCompletionSource estopEntered, TaskCompletionSource releaseEstop)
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

        public async Task SendEmergencyStopAsync(CancellationToken ct = default)
        {
            await Task.Yield();
            _estopEntered.TrySetResult();
            await _releaseEstop.Task.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
            ErrorOccurred?.Invoke("Serial emergency stop (0x18) failed: Timed out waiting for serial write lock.");
        }

        public void Dispose() => IsConnected = false;
    }

    private sealed class ControlledAsyncWriteStream : Stream
    {
        private readonly object _gate = new();
        private readonly MemoryStream _written = new();
        private readonly bool _ignoreCancellationToken;
        private TaskCompletionSource<bool> _writeStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource<bool>? _activeWriteTcs;

        public ControlledAsyncWriteStream(bool stallNextWrite, bool ignoreCancellationToken = false)
        {
            StallNextWrite = stallNextWrite;
            _ignoreCancellationToken = ignoreCancellationToken;
        }

        public bool StallNextWrite { get; set; }
        public Exception? NextWriteException { get; set; }

        public byte[] WrittenBytes
        {
            get
            {
                lock (_gate)
                {
                    return _written.ToArray();
                }
            }
        }

        public async Task WaitForWriteStartAsync(TimeSpan timeout)
        {
            Task startTask;
            lock (_gate)
            {
                startTask = _writeStarted.Task;
            }

            Task completed = await Task.WhenAny(startTask, Task.Delay(timeout)).ConfigureAwait(false);
            if (!ReferenceEquals(completed, startTask))
            {
                throw new TimeoutException("Timed out waiting for async stream write to begin.");
            }
        }

        public void CompleteActiveWrite()
        {
            TaskCompletionSource<bool>? tcs;
            lock (_gate)
            {
                tcs = _activeWriteTcs;
            }

            tcs?.TrySetResult(true);
        }

        public void AbortActiveWrite()
        {
            TaskCompletionSource<bool>? tcs;
            lock (_gate)
            {
                tcs = _activeWriteTcs;
            }

            tcs?.TrySetException(new IOException("The I/O operation has been aborted because of either a thread exit or an application request."));
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Exception? exceptionToThrow = NextWriteException;
            if (exceptionToThrow != null)
            {
                NextWriteException = null;
                return ValueTask.FromException(exceptionToThrow);
            }

            if (!StallNextWrite)
            {
                lock (_gate)
                {
                    _written.Write(buffer.Span);
                    _writeStarted.TrySetResult(true);
                }

                return ValueTask.CompletedTask;
            }

            return new ValueTask(WriteStalledAsync(buffer.ToArray(), cancellationToken));
        }

        private async Task WriteStalledAsync(byte[] payload, CancellationToken cancellationToken)
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
            {
                _activeWriteTcs = tcs;
                _writeStarted.TrySetResult(true);
            }

            CancellationTokenRegistration reg = default;
            if (!_ignoreCancellationToken)
            {
                reg = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
            }

            try
            {
                await tcs.Task.ConfigureAwait(false);
                lock (_gate)
                {
                    _written.Write(payload, 0, payload.Length);
                }
            }
            finally
            {
                reg.Dispose();
                lock (_gate)
                {
                    if (ReferenceEquals(_activeWriteTcs, tcs))
                    {
                        _activeWriteTcs = null;
                    }
                    _writeStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                }
            }
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            lock (_gate)
            {
                _written.Write(buffer, offset, count);
            }
        }
    }
}
