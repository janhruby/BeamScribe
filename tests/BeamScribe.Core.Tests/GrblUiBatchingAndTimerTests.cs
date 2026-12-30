using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BeamScribe.Core.Grbl;
using BeamScribe.Core.Models;
using Xunit;

namespace BeamScribe.Core.Tests;

public class GrblUiBatchingAndTimerTests
{
    private readonly ITestOutputHelper _output;

    public GrblUiBatchingAndTimerTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void BatchObservableCollection_TrimsAndAppendsInSingleNotification()
    {
        var collection = new BatchObservableCollection<string>();
        var events = new List<NotifyCollectionChangedAction>();
        collection.CollectionChanged += (_, e) => events.Add(e.Action);

        // Single add below cap uses incremental Add
        collection.AppendBatch(new[] { "line-0" }, maxCount: 500);
        Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Add, events[0]);
        Assert.Single(collection);

        // Batch append staying under cap raises a single Reset
        events.Clear();
        var batch1 = Enumerable.Range(1, 299).Select(i => $"line-{i}").ToList();
        collection.AppendBatch(batch1, maxCount: 500);
        Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Reset, events[0]);
        Assert.Equal(300, collection.Count);

        // Batch append overflowing cap trims excess in one step and raises a single Reset
        events.Clear();
        var batch2 = Enumerable.Range(300, 350).Select(i => $"line-{i}").ToList();
        collection.AppendBatch(batch2, maxCount: 500);
        Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Reset, events[0]);
        Assert.Equal(500, collection.Count);
        Assert.Equal("line-150", collection[0]);
        Assert.Equal("line-649", collection[^1]);

        // Batch larger than maxCount keeps only the trailing maxCount items in one Reset
        events.Clear();
        var batch3 = Enumerable.Range(1000, 1200).Select(i => $"line-{i}").ToList();
        collection.AppendBatch(batch3, maxCount: 500);
        Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Reset, events[0]);
        Assert.Equal(500, collection.Count);
        Assert.Equal("line-1700", collection[0]);
        Assert.Equal("line-2199", collection[^1]);
    }

    [Fact]
    public void BatchObservableCollection_RaisesConsistentPropertyAndCollectionNotificationsAcrossMixedAppends()
    {
        var collection = new BatchObservableCollection<string>();
        var notifications = new List<string>();
        int trackedCount = 0;

        ((System.ComponentModel.INotifyPropertyChanged)collection).PropertyChanged += (_, e) =>
            notifications.Add($"Prop:{e.PropertyName}:{collection.Count}");

        collection.CollectionChanged += (_, e) =>
        {
            notifications.Add($"Coll:{e.Action}:{collection.Count}");
            trackedCount = e.Action switch
            {
                NotifyCollectionChangedAction.Reset => collection.Count,
                NotifyCollectionChangedAction.Add => trackedCount + (e.NewItems?.Count ?? 0),
                NotifyCollectionChangedAction.Remove => trackedCount - (e.OldItems?.Count ?? 0),
                _ => trackedCount
            };
            Assert.Equal(collection.Count, trackedCount);
        };

        // 67 initial lines followed by a 2-line batch (67 -> 69)
        collection.AppendBatch(Enumerable.Range(0, 67).Select(i => $"line-{i}").ToList(), maxCount: 500);
        Assert.Equal(new[] { "Prop:Count:67", "Prop:Item[]:67", "Coll:Reset:67" }, notifications);

        notifications.Clear();
        collection.AppendBatch(new[] { "line-67", "line-68" }, maxCount: 500);
        Assert.Equal(new[] { "Prop:Count:69", "Prop:Item[]:69", "Coll:Reset:69" }, notifications);

        // Single-item add below cap
        notifications.Clear();
        collection.AppendBatch(new[] { "line-69" }, maxCount: 500);
        Assert.Equal(new[] { "Prop:Count:70", "Prop:Item[]:70", "Coll:Add:70" }, notifications);

        // Overflow trim at maxCount
        notifications.Clear();
        collection.AppendBatch(Enumerable.Range(70, 450).Select(i => $"line-{i}").ToList(), maxCount: 500);
        Assert.Equal(new[] { "Prop:Count:500", "Prop:Item[]:500", "Coll:Reset:500" }, notifications);
        Assert.Equal(500, trackedCount);
        Assert.Equal("line-20", collection[0]);
        Assert.Equal("line-519", collection[^1]);
    }

    [Fact]
    public void FormatLogEntry_PreservesExactPrefixAndTimestampFormat()
    {
        var ts = new DateTime(2026, 5, 10, 9, 4, 7);

        Assert.Equal("09:04:07 >> G1 X10 Y20 F1500", GrblUiFlushBatcher.FormatLogEntry(new GrblLogEntry(ts, LogDirection.Tx, "G1 X10 Y20 F1500")));
        Assert.Equal("09:04:07 << ok", GrblUiFlushBatcher.FormatLogEntry(new GrblLogEntry(ts, LogDirection.Rx, "ok")));
        Assert.Equal("09:04:07 ** Connected.", GrblUiFlushBatcher.FormatLogEntry(new GrblLogEntry(ts, LogDirection.System, "Connected.")));
    }

    [Fact]
    public async Task StreamJob_10000Lines_CoalescesUiFlushesAtOrBelow20HzAndScrollsOncePerBatch()
    {
        const int totalLines = 10_000;
        const int maxConsoleLines = 500;

        var fake = new AsyncAckGrblTransport();
        using var grbl = new GrblController(transportFactory: _ => fake);
        await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(
                StreamingMode: GrblStreamingMode.Buffered,
                RxBufferSizeBytes: 127,
                StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

        var consoleLines = new BatchObservableCollection<string>();
        int dispatchCallbacks = 0;
        int flushCallbacks = 0;
        int scrollCalls = 0;
        JobProgress? lastProgress = null;
        var uiLock = new object();

        consoleLines.CollectionChanged += (_, e) =>
        {
            if ((e.Action == NotifyCollectionChangedAction.Add || e.Action == NotifyCollectionChangedAction.Reset)
                && consoleLines.Count > 0)
            {
                scrollCalls++;
            }
        };

        using var batcher = new GrblUiFlushBatcher(
            dispatch: action =>
            {
                Interlocked.Increment(ref dispatchCallbacks);
                lock (uiLock)
                {
                    action();
                }
            },
            onFlush: (lines, progress) =>
            {
                flushCallbacks++;
                if (lines.Count > 0)
                {
                    consoleLines.AppendBatch(lines, maxConsoleLines);
                }

                if (progress != null)
                {
                    lastProgress = progress;
                }
            },
            flushIntervalMs: GrblUiFlushBatcher.DefaultFlushIntervalMs);

        grbl.LogAdded += batcher.EnqueueLog;

        var jobLines = new List<string>(totalLines);
        for (int i = 0; i < totalLines; i++)
        {
            jobLines.Add($"G1 X{i % 100} Y{i / 100} F3000 S500");
        }

        var sw = Stopwatch.StartNew();
        await grbl.StreamJobAsync(jobLines, batcher, TestContext.Current.CancellationToken);
        sw.Stop();

        lock (uiLock)
        {
            batcher.FlushNow();
        }

        double elapsedSeconds = Math.Max(sw.Elapsed.TotalSeconds, 0.1);
        double callbacksPerSecond = dispatchCallbacks / elapsedSeconds;
        int maxAllowedCallbacks = Math.Max(2, (int)Math.Ceiling(elapsedSeconds * 20.0) + 1);

        _output.WriteLine(
            $"10,000-line buffered stream: elapsed={sw.ElapsedMilliseconds} ms, " +
            $"dispatchCallbacks={dispatchCallbacks} ({callbacksPerSecond:0.0}/s), " +
            $"flushCallbacks={flushCallbacks}, scrollCalls={scrollCalls}");

        Assert.True(
            dispatchCallbacks <= maxAllowedCallbacks,
            $"Expected <= {maxAllowedCallbacks} UI dispatch callbacks over {elapsedSeconds:0.00}s (<=20 Hz), got {dispatchCallbacks}.");
        Assert.True(
            scrollCalls <= flushCallbacks,
            $"Expected at most one scroll pass per flush batch (scrollCalls={scrollCalls}, flushCallbacks={flushCallbacks}).");
        Assert.Equal(maxConsoleLines, consoleLines.Count);
        Assert.NotNull(lastProgress);
        Assert.Equal(totalLines, lastProgress!.CompletedLines);
        Assert.Equal(100.0, lastProgress.Percent);
        Assert.Matches(new Regex(@"^\d{2}:\d{2}:\d{2} (>>|<<|\*\*) "), consoleLines[^1]);

        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task WaitUntilAsync_CancelsDelayTimersImmediatelyOnAck()
    {
        const int lineCount = 1_500;
        var fake = new AsyncAckGrblTransport();

        using var grbl = new GrblController(transportFactory: _ => fake);
        await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(
                StreamingMode: GrblStreamingMode.Synchronous,
                StatusPollIntervalMs: 0,
                CommandAckTimeoutSeconds: 60), TestContext.Current.CancellationToken);

        var lines = Enumerable.Range(0, lineCount)
            .Select(i => $"G1 X{i % 50} Y{i / 50} F3000")
            .ToList();

        // Warm up thread pool and measure baseline timer count
        await grbl.StreamJobAsync(new[] { "G21", "G90" }, externalCt: TestContext.Current.CancellationToken);
        long timersBefore = Timer.ActiveCount;

        await grbl.StreamJobAsync(lines, externalCt: TestContext.Current.CancellationToken);

        // Measure immediately (well before the 1,000 ms Task.Delay slice would naturally expire)
        long timersAfter = Timer.ActiveCount;
        long timerDelta = timersAfter - timersBefore;

        _output.WriteLine($"Timer.ActiveCount before={timersBefore}, after={timersAfter}, delta={timerDelta} for {lineCount} synchronous waits");

        // Without linked CTS cancellation, ~1,000-1,500 1-second delay timers remain queued in TimerQueue.
        Assert.True(
            timerDelta < 50,
            $"Expected per-wait delay timers to be cancelled immediately (delta < 50), but Timer.ActiveCount grew by {timerDelta}.");

        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task StreamJob_WatchdogPausesDuringHoldAndDoor_AndTriggersM5OnAckTimeout()
    {
        var timeProvider = new ManualTimeProvider();
        var fake = new FakeCallbackTransport();
        var sentLines = new List<string>();
        var firstLineSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondLineSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        fake.OnSendLine = line =>
        {
            lock (sentLines)
            {
                sentLines.Add(line);
            }

            if (line == "G1 X10 F1000")
            {
                firstLineSent.TrySetResult();
            }
            else if (line == "G1 X20 F1000")
            {
                secondLineSent.TrySetResult();
            }
        };

        using var grbl = new GrblController(
            simSpeedMultiplier: 1.0,
            transportFactory: _ => fake,
            timeProvider: timeProvider);

        await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(
                StreamingMode: GrblStreamingMode.Synchronous,
                StatusPollIntervalMs: 0,
                CommandAckTimeoutSeconds: 5), TestContext.Current.CancellationToken);

        Task jobTask = grbl.StreamJobAsync(["G1 X10 F1000", "G1 X20 F1000"], externalCt: TestContext.Current.CancellationToken);
        await firstLineSent.Task.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        await Task.Delay(20, TestContext.Current.CancellationToken);

        // Pause in Hold for 15s (3x the 5s timeout) — must NOT time out or send M5.
        fake.EmitLine("<Hold:0|MPos:0.000,0.000,0.000|FS:0,0>");
        for (int s = 0; s < 15; s++)
        {
            timeProvider.Advance(TimeSpan.FromSeconds(1));
            await Task.Yield();
        }

        Assert.False(jobTask.IsCompleted);
        Assert.DoesNotContain("M5", sentLines);

        // Transition to Door for another 15s — must NOT time out or send M5.
        fake.EmitLine("<Door:0|MPos:0.000,0.000,0.000|FS:0,0>");
        for (int s = 0; s < 15; s++)
        {
            timeProvider.Advance(TimeSpan.FromSeconds(1));
            await Task.Yield();
        }

        Assert.False(jobTask.IsCompleted);
        Assert.DoesNotContain("M5", sentLines);

        // Resume to Run and acknowledge first line.
        fake.EmitLine("<Run|MPos:0.000,0.000,0.000|FS:1000,500>");
        fake.EmitLine("ok");
        await secondLineSent.Task.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        await Task.Delay(20, TestContext.Current.CancellationToken);

        // Advance 4s without ack — still under the 5s timeout.
        for (int s = 0; s < 4; s++)
        {
            timeProvider.Advance(TimeSpan.FromSeconds(1));
            await Task.Yield();
        }

        Assert.False(jobTask.IsCompleted);

        // Advance past the 5s timeout — must send M5 and throw TimeoutException.
        timeProvider.Advance(TimeSpan.FromSeconds(2));
        TimeoutException ex = await Assert.ThrowsAsync<TimeoutException>(() => jobTask.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken));
        Assert.Contains("Timed out after 5s", ex.Message, StringComparison.Ordinal);
        Assert.Contains("M5", sentLines);

        await grbl.DisconnectAsync();
    }

    [Fact]
    public async Task ImmediateFlush_DeliversAlarmAndEmergencyStopLinesWithoutWaitingForTimer()
    {
        var fake = new FakeCallbackTransport();
        int sent = 0;
        fake.OnSendLine = _ =>
        {
            sent++;
            if (sent <= 3)
            {
                fake.EmitLine("ok");
            }
            else
            {
                fake.EmitLine("ALARM:1");
            }
        };

        using var grbl = new GrblController(transportFactory: _ => fake);
        await grbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

        var consoleLines = new BatchObservableCollection<string>();
        using var alertFlushed = new ManualResetEventSlim(false);
        var uiLock = new object();

        // Use a very long timer interval (10 seconds) to prove immediate flush bypasses the timer.
        using var batcher = new GrblUiFlushBatcher(
            dispatch: action =>
            {
                lock (uiLock)
                {
                    action();
                }
            },
            onFlush: (lines, _) =>
            {
                if (lines.Count > 0)
                {
                    consoleLines.AppendBatch(lines, 500);
                    if (lines.Any(l => l.StartsWith("[ALERT]", StringComparison.Ordinal)))
                    {
                        alertFlushed.Set();
                    }
                }
            },
            flushIntervalMs: 10_000);

        grbl.LogAdded += batcher.EnqueueLog;
        grbl.AlarmOrErrorReceived += msg =>
        {
            batcher.EnqueueLine($"[ALERT] {msg}");
            batcher.RequestImmediateFlush();
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            grbl.StreamJobAsync(new[] { "G21", "G90", "G0 X10", "G1 X20 F1000", "G1 X30 F1000" }, batcher, TestContext.Current.CancellationToken));

        Assert.True(alertFlushed.Wait(TimeSpan.FromMilliseconds(250), TestContext.Current.CancellationToken), "Expected [ALERT] line to flush immediately without waiting for timer.");

        lock (uiLock)
        {
            batcher.FlushNow();
        }

        Assert.Contains(consoleLines, l => l.Contains("ALARM:1", StringComparison.Ordinal));
        Assert.Contains(consoleLines, l => l.StartsWith("[ALERT]", StringComparison.Ordinal) && l.Contains("Hard limit", StringComparison.Ordinal));

        // Verify EmergencyStopAsync + FlushNow immediately surfaces the E-STOP log entry
        await grbl.EmergencyStopAsync();
        lock (uiLock)
        {
            batcher.FlushNow();
        }

        Assert.Contains(consoleLines, l => l.Contains("EMERGENCY STOP", StringComparison.Ordinal));
        await grbl.DisconnectAsync();
    }

    [Fact]
    public void SustainedStreaming_MaintainsBoundedFlushCadenceAtOrBelow20Hz()
    {
        const int simulatedDurationMs = 600;
        const int stepMs = 5;
        const int itemsPerStep = 25;

        var timeProvider = new ManualTimeProvider();
        int dispatchCallbacks = 0;
        int totalLinesFlushed = 0;
        var uiLock = new object();

        using var batcher = new GrblUiFlushBatcher(
            dispatch: action =>
            {
                Interlocked.Increment(ref dispatchCallbacks);
                lock (uiLock)
                {
                    action();
                }
            },
            onFlush: (lines, _) =>
            {
                totalLinesFlushed += lines.Count;
            },
            flushIntervalMs: GrblUiFlushBatcher.DefaultFlushIntervalMs,
            timeProvider: timeProvider);

        // Simulate continuous streaming for 600 ms in 5 ms steps (10 ticks at 60 ms = 16.7 Hz)
        int emitted = 0;
        int steps = simulatedDurationMs / stepMs;
        for (int step = 0; step < steps; step++)
        {
            for (int i = 0; i < itemsPerStep; i++)
            {
                batcher.EnqueueLog(new GrblLogEntry(timeProvider.GetUtcNow().UtcDateTime, LogDirection.Tx, $"G1 X{emitted} Y0 F3000"));
                batcher.EnqueueLog(new GrblLogEntry(timeProvider.GetUtcNow().UtcDateTime, LogDirection.Rx, "ok"));
                batcher.Report(new JobProgress(emitted, 10_000, emitted / 100.0));
                emitted++;
            }

            timeProvider.Advance(TimeSpan.FromMilliseconds(stepMs));
        }

        int callbacksDuringStream = Volatile.Read(ref dispatchCallbacks);
        double elapsedSeconds = simulatedDurationMs / 1000.0;
        double callbacksPerSecond = callbacksDuringStream / elapsedSeconds;

        lock (uiLock)
        {
            batcher.FlushNow();
        }

        _output.WriteLine(
            $"Sustained stream ({simulatedDurationMs} ms simulated, {emitted * 2} log lines): " +
            $"dispatchCallbacks={callbacksDuringStream} ({callbacksPerSecond:0.0}/s), totalLinesFlushed={totalLinesFlushed}");

        int expectedTicks = simulatedDurationMs / GrblUiFlushBatcher.DefaultFlushIntervalMs;
        Assert.Equal(expectedTicks, callbacksDuringStream);
        Assert.True(callbacksDuringStream >= 3, $"Expected multiple periodic flushes over {simulatedDurationMs} ms, got {callbacksDuringStream}.");
        Assert.True(callbacksPerSecond <= 20.0, $"Expected <= 20 Hz flush rate, got {callbacksPerSecond:0.0} Hz.");
        Assert.Equal(emitted * 2, totalLinesFlushed);

        // Verify the timer stays idle when no new updates arrive, and restarts cleanly on new input.
        timeProvider.Advance(TimeSpan.FromMilliseconds(GrblUiFlushBatcher.DefaultFlushIntervalMs * 5));
        Assert.Equal(callbacksDuringStream, Volatile.Read(ref dispatchCallbacks));

        batcher.EnqueueLine("post-idle-line");
        timeProvider.Advance(TimeSpan.FromMilliseconds(GrblUiFlushBatcher.DefaultFlushIntervalMs));
        Assert.Equal(callbacksDuringStream + 1, Volatile.Read(ref dispatchCallbacks));
        Assert.Equal((emitted * 2) + 1, totalLinesFlushed);
    }

    [Fact]
    public async Task BatcherDispose_StopsTimerAndPreventsFurtherCallbacks()
    {
        int dispatchCount = 0;
        var batcher = new GrblUiFlushBatcher(
            dispatch: action =>
            {
                Interlocked.Increment(ref dispatchCount);
                action();
            },
            onFlush: (_, _) => { },
            flushIntervalMs: 50);

        batcher.EnqueueLine("before-dispose");
        batcher.Dispose();

        // Subsequent enqueues after dispose must be ignored
        batcher.EnqueueLine("after-dispose");
        batcher.Report(new JobProgress(1, 1, 100.0));
        batcher.RequestImmediateFlush();
        batcher.FlushNow();

        await Task.Delay(150, TestContext.Current.CancellationToken);
        Assert.Equal(0, Volatile.Read(ref dispatchCount));
    }

    [Fact]
    public async Task Benchmark_BaselinePerLineDispatchVsBatchedFlush_ShowsDramaticCallbackReduction()
    {
        const int lineCount = 4_000;
        const int maxConsoleLines = 500;
        var jobLines = Enumerable.Range(0, lineCount)
            .Select(i => $"G1 X{i * 0.5:0.0} Y{(i % 20) * 0.5:0.0} F3000 S500")
            .ToList();

        // 1. Baseline: simulate pre-fix behavior (per-line BeginInvoke for TX, RX, progress + RemoveAt(0) + ScrollIntoView per Add)
        int baselineDispatcherCalls = 0;
        int baselineScrollCalls = 0;
        var baselineCollection = new ObservableCollection<string>();
        baselineCollection.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add && baselineCollection.Count > 0)
            {
                baselineScrollCalls++;
            }
        };

        var baselineFake = new AsyncAckGrblTransport();
        using var baselineGrbl = new GrblController(transportFactory: _ => baselineFake);
        await baselineGrbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(StreamingMode: GrblStreamingMode.Buffered, RxBufferSizeBytes: 127, StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

        var baselineUiLock = new object();
        baselineGrbl.LogAdded += entry =>
        {
            Interlocked.Increment(ref baselineDispatcherCalls);
            lock (baselineUiLock)
            {
                baselineCollection.Add(GrblUiFlushBatcher.FormatLogEntry(entry));
                while (baselineCollection.Count > maxConsoleLines)
                {
                    baselineCollection.RemoveAt(0);
                }
            }
        };

        var baselineProgress = new InlineProgress<JobProgress>(_ =>
        {
            Interlocked.Increment(ref baselineDispatcherCalls);
        });

        var baselineSw = Stopwatch.StartNew();
        await baselineGrbl.StreamJobAsync(jobLines, baselineProgress, TestContext.Current.CancellationToken);
        baselineSw.Stop();
        await baselineGrbl.DisconnectAsync();

        // 2. Post-fix: GrblUiFlushBatcher + BatchObservableCollection
        int batchedDispatcherCalls = 0;
        int batchedScrollCalls = 0;
        var batchedCollection = new BatchObservableCollection<string>();
        batchedCollection.CollectionChanged += (_, e) =>
        {
            if ((e.Action == NotifyCollectionChangedAction.Add || e.Action == NotifyCollectionChangedAction.Reset)
                && batchedCollection.Count > 0)
            {
                batchedScrollCalls++;
            }
        };

        var batchedFake = new AsyncAckGrblTransport();
        using var batchedGrbl = new GrblController(transportFactory: _ => batchedFake);
        await batchedGrbl.ConnectAsync("COM1", 115200, new GrblConnectionOptions(StreamingMode: GrblStreamingMode.Buffered, RxBufferSizeBytes: 127, StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

        var batchedUiLock = new object();
        using var batcher = new GrblUiFlushBatcher(
            dispatch: action =>
            {
                Interlocked.Increment(ref batchedDispatcherCalls);
                lock (batchedUiLock)
                {
                    action();
                }
            },
            onFlush: (lines, _) =>
            {
                if (lines.Count > 0)
                {
                    batchedCollection.AppendBatch(lines, maxConsoleLines);
                }
            },
            flushIntervalMs: GrblUiFlushBatcher.DefaultFlushIntervalMs);

        batchedGrbl.LogAdded += batcher.EnqueueLog;

        var batchedSw = Stopwatch.StartNew();
        await batchedGrbl.StreamJobAsync(jobLines, batcher, TestContext.Current.CancellationToken);
        lock (batchedUiLock)
        {
            batcher.FlushNow();
        }
        batchedSw.Stop();
        await batchedGrbl.DisconnectAsync();

        _output.WriteLine(
            $"Baseline ({lineCount} lines): {baselineSw.ElapsedMilliseconds} ms, " +
            $"dispatcherCallbacks={baselineDispatcherCalls}, scrollCalls={baselineScrollCalls}");
        _output.WriteLine(
            $"Post-fix ({lineCount} lines): {batchedSw.ElapsedMilliseconds} ms, " +
            $"dispatcherCallbacks={batchedDispatcherCalls}, scrollCalls={batchedScrollCalls}");

        // Baseline posts ~3 callbacks per line (TX + RX + progress) and ~2 scrolls per line
        Assert.True(baselineDispatcherCalls >= lineCount * 3);
        Assert.True(baselineScrollCalls >= lineCount * 2);

        // Post-fix reduces dispatcher callbacks and scroll passes by >100x
        Assert.True(
            batchedDispatcherCalls * 100 < baselineDispatcherCalls,
            $"Expected >100x dispatcher callback reduction (baseline={baselineDispatcherCalls}, batched={batchedDispatcherCalls}).");
        Assert.True(
            batchedScrollCalls * 100 < baselineScrollCalls,
            $"Expected >100x scroll call reduction (baseline={baselineScrollCalls}, batched={batchedScrollCalls}).");
        Assert.Equal(maxConsoleLines, batchedCollection.Count);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly List<ManualTimer> _timers = [];
        private long _currentTicks = new DateTimeOffset(2026, 5, 10, 9, 0, 0, TimeSpan.Zero).Ticks;

        public long CurrentTicks => _currentTicks;

        public override DateTimeOffset GetUtcNow() => new(_currentTicks, TimeSpan.Zero);

        public override long GetTimestamp() => _currentTicks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            timer.Change(dueTime, period);
            _timers.Add(timer);
            return timer;
        }

        public void Advance(TimeSpan delta)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(delta, TimeSpan.Zero);

            long targetTicks = _currentTicks + delta.Ticks;
            while (true)
            {
                ManualTimer? nextTimer = null;
                long earliestDue = long.MaxValue;

                foreach (ManualTimer timer in _timers)
                {
                    if (timer.NextDueTicks is long due && due <= targetTicks && due < earliestDue)
                    {
                        earliestDue = due;
                        nextTimer = timer;
                    }
                }

                if (nextTimer == null)
                {
                    _currentTicks = targetTicks;
                    break;
                }

                _currentTicks = earliestDue;
                nextTimer.Fire(earliestDue);
            }
        }

        private sealed class ManualTimer(ManualTimeProvider provider, TimerCallback callback, object? state) : ITimer
        {
            private long _periodTicks = Timeout.Infinite;
            private bool _disposed;

            public long? NextDueTicks { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                if (_disposed)
                {
                    return false;
                }

                if (dueTime == Timeout.InfiniteTimeSpan)
                {
                    NextDueTicks = null;
                    _periodTicks = Timeout.Infinite;
                    return true;
                }

                ArgumentOutOfRangeException.ThrowIfLessThan(dueTime, TimeSpan.Zero);
                NextDueTicks = provider.CurrentTicks + dueTime.Ticks;
                _periodTicks = period == Timeout.InfiniteTimeSpan || period <= TimeSpan.Zero
                    ? Timeout.Infinite
                    : period.Ticks;
                return true;
            }

            public void Fire(long fireTicks)
            {
                if (_disposed)
                {
                    return;
                }

                // Update next due time before invoking callback so re-entrant Change/Dispose calls win.
                NextDueTicks = _periodTicks > 0 ? fireTicks + _periodTicks : null;
                callback(state);
            }

            public void Dispose()
            {
                _disposed = true;
                NextDueTicks = null;
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class InlineProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }

    private sealed class AsyncAckGrblTransport : IGrblTransport
    {
        public bool IsConnected { get; private set; }
        public string PortName { get; private set; } = string.Empty;

        public event Action<string>? LineReceived;
        public event Action<string>? ErrorOccurred { add { } remove { } }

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

        public Task SendLineAsync(string line, CancellationToken ct = default)
        {
            ThreadPool.QueueUserWorkItem(_ => LineReceived?.Invoke("ok"));
            return Task.CompletedTask;
        }

        public void SendRealtimeByte(byte value) { }

        public void Dispose() => IsConnected = false;
    }

    private sealed class FakeCallbackTransport : IGrblTransport
    {
        public bool IsConnected { get; private set; }
        public string PortName { get; private set; } = string.Empty;
        public Action<string>? OnSendLine { get; set; }

        public event Action<string>? LineReceived;
        public event Action<string>? ErrorOccurred { add { } remove { } }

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

        public Task SendLineAsync(string line, CancellationToken ct = default)
        {
            OnSendLine?.Invoke(line);
            return Task.CompletedTask;
        }

        public void SendRealtimeByte(byte value) { }
        public void EmitLine(string line) => LineReceived?.Invoke(line);
        public void Dispose() => IsConnected = false;
    }
}
