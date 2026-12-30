using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;
using Xunit;

namespace BeamScribe.Core.Tests;

public class PathOptimizerTests
{
    [Fact]
    public async Task ToolpathGenerator_Generate_60000OpenPolylines_CompletesPromptlyAndHonorsCancellation()
    {
        var doc = CreateOpenPolylinesDocument(60_000, LaserOperationMode.Line, passes: 1);
        var profile = new MachineProfile { MaxSValue = 1000 };
        var generator = new ToolpathGenerator();

        // 1. Pre-cancelled token throws immediately
        using (var preCancelled = new CancellationTokenSource())
        {
            preCancelled.Cancel();
            Assert.Throws<OperationCanceledException>(() => generator.Generate(doc, profile, preCancelled.Token));
        }

        // 2. Proof harness check: CancelAfter(250) finishes promptly (OperationCanceledException or fast completion)
        using (var cts = new CancellationTokenSource())
        {
            var worker = Task.Run(() => generator.Generate(doc, profile, cts.Token));
            cts.CancelAfter(250);

            var completed = await Task.WhenAny(worker, Task.Delay(250 + 2_500, TestContext.Current.CancellationToken));
            Assert.Same(worker, completed);

            try
            {
                await worker;
            }
            catch (OperationCanceledException)
            {
                // Expected when cancellation fires before generation finishes
            }
        }

        // 3. Uncancelled generation completes in bounded time and emits all 60,000 cut moves
        var sw = Stopwatch.StartNew();
        var job = generator.Generate(doc, profile, CancellationToken.None);
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds < 5_000, $"Expected bounded completion, took {sw.ElapsedMilliseconds} ms.");
        Assert.Equal(60_000, job.Moves.Count(m => !m.IsTravel));
    }

    [Fact]
    public async Task PathOptimizer_OptimizeLineOrder_HonorsCancellationMidSearch()
    {
        var open = new List<Polyline2D>(20_000);
        for (int i = 0; i < 20_000; i++)
        {
            double x = (i % 200) * 2.0;
            double y = (i / 200) * 2.0;
            open.Add(new Polyline2D(new[] { new Point2D(x, y), new Point2D(x + 1.0, y) }, isClosed: false));
        }

        // Pre-cancelled check
        using (var preCancelled = new CancellationTokenSource())
        {
            preCancelled.Cancel();
            Assert.Throws<OperationCanceledException>(() =>
                PathOptimizer.OptimizeLineOrder(Array.Empty<Polyline2D>(), open, Point2D.Zero, cancellationToken: preCancelled.Token));
        }

        // Arm cancellation only after input collection, when the exact O(N^2) search is starting.
        using var cts = new CancellationTokenSource();
        var searchStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IEnumerable<Polyline2D> OpenPolylinesAndArmCancellation()
        {
            foreach (var polyline in open)
            {
                yield return polyline;
            }

            searchStarted.TrySetResult();
            cts.CancelAfter(20);
        }

        var worker = Task.Factory.StartNew(
            () => PathOptimizer.OptimizeLineOrder(
                Array.Empty<Polyline2D>(),
                OpenPolylinesAndArmCancellation(),
                Point2D.Zero,
                exactNearestNeighborThreshold: 20_000,
                cts.Token),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        var started = await Task.WhenAny(searchStarted.Task, Task.Delay(10_000, TestContext.Current.CancellationToken));
        Assert.Same(searchStarted.Task, started);

        var completed = await Task.WhenAny(worker, Task.Delay(5_000, TestContext.Current.CancellationToken));
        Assert.Same(worker, completed);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => worker);
    }

    [Fact]
    public void PathOptimizer_OptimizeLineOrder_AboveThreshold_PreservesInnerBeforeOuterContainment()
    {
        var closed = new List<Polyline2D>();
        const int pairCount = 20;

        // Add outer contours BEFORE inner holes so post-order containment must reorder them
        for (int i = 0; i < pairCount; i++)
        {
            double ox = (i % 5) * 40.0;
            double oy = (i / 5) * 40.0;
            closed.Add(CreateSquare(ox, oy, 30.0));
            closed.Add(CreateSquare(ox + 10.0, oy + 10.0, 10.0));
        }

        var ordered = PathOptimizer.OptimizeLineOrder(
            closed,
            Array.Empty<Polyline2D>(),
            Point2D.Zero,
            exactNearestNeighborThreshold: 5,
            CancellationToken.None);

        Assert.Equal(pairCount * 2, ordered.Count);

        for (int i = 0; i < pairCount; i++)
        {
            double ox = (i % 5) * 40.0;
            double oy = (i / 5) * 40.0;
            double innerCenterX = ox + 15.0;
            double innerCenterY = oy + 15.0;

            int innerIndex = ordered.FindIndex(p =>
                Math.Abs(p.GetBounds().Width - 10.0) < 0.1 &&
                Math.Abs(p.GetBounds().Center.X - innerCenterX) < 0.1 &&
                Math.Abs(p.GetBounds().Center.Y - innerCenterY) < 0.1);

            int outerIndex = ordered.FindIndex(p =>
                Math.Abs(p.GetBounds().Width - 30.0) < 0.1 &&
                Math.Abs(p.GetBounds().Center.X - innerCenterX) < 0.1 &&
                Math.Abs(p.GetBounds().Center.Y - innerCenterY) < 0.1);

            Assert.True(innerIndex >= 0 && outerIndex >= 0, $"Missing inner or outer contour for pair {i}.");
            Assert.True(innerIndex < outerIndex, $"Inner hole (idx {innerIndex}) must be emitted before outer contour (idx {outerIndex}) for pair {i}.");
        }
    }

    [Fact]
    public void PathOptimizer_OptimizeLineOrder_AboveThreshold_ReversesOpenPolylineWhenEndpointIsCloser()
    {
        var open = new[]
        {
            new Polyline2D(new[] { new Point2D(10, 0), new Point2D(1, 0) }, isClosed: false),
            new Polyline2D(new[] { new Point2D(30, 0), new Point2D(12, 0) }, isClosed: false),
            new Polyline2D(new[] { new Point2D(50, 0), new Point2D(32, 0) }, isClosed: false)
        };

        var ordered = PathOptimizer.OptimizeLineOrder(
            Array.Empty<Polyline2D>(),
            open,
            Point2D.Zero,
            exactNearestNeighborThreshold: 1,
            CancellationToken.None);

        Assert.Equal(3, ordered.Count);
        Assert.Equal(new Point2D(1, 0), ordered[0].Points[0]);
        Assert.Equal(new Point2D(10, 0), ordered[0].Points[^1]);
        Assert.Equal(new Point2D(12, 0), ordered[1].Points[0]);
        Assert.Equal(new Point2D(30, 0), ordered[1].Points[^1]);
        Assert.Equal(new Point2D(32, 0), ordered[2].Points[0]);
        Assert.Equal(new Point2D(50, 0), ordered[2].Points[^1]);
    }

    [Theory]
    [InlineData(LaserOperationMode.Line)]
    [InlineData(LaserOperationMode.Dashed)]
    public void ToolpathGenerator_Generate_ExceedingMoveLowerBoundBeforeOptimization_RejectsPromptly(LaserOperationMode mode)
    {
        var doc = CreateOpenPolylinesDocument(10_000, mode, passes: 2);
        var profile = new MachineProfile { MaxSValue = 1000 };
        var limits = new ToolpathLimits
        {
            MaxTotalMovesPerJob = 100,
            MaxExactNearestNeighborPolylines = 10_000
        };
        var generator = new ToolpathGenerator(limits);

        var sw = Stopwatch.StartNew();
        var ex = Assert.Throws<ToolpathLimitExceededException>(() => generator.Generate(doc, profile, TestContext.Current.CancellationToken));
        sw.Stop();

        Assert.Equal(nameof(ToolpathLimits.MaxTotalMovesPerJob), ex.LimitName);
        Assert.True(sw.ElapsedMilliseconds < 1_000, $"Expected fast pre-optimization rejection, took {sw.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public async Task ToolpathOverlayCoordinator_CancellationDuringOptimization_DoesNotTriggerLimitError()
    {
        var largeDoc = LaserDocument.CreateDefault();
        var largeLayer = largeDoc.Layers[0];
        largeLayer.Mode = LaserOperationMode.Line;
        largeLayer.Passes = 1;
        largeLayer.DashLengthMm = 3.0;
        largeLayer.DashGapMm = 2.0;

        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstExited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        largeDoc.Shapes.Add(new SignalingPolylinesShape(
            CreateOpenPolylines(12_000),
            () => firstStarted.TrySetResult())
        {
            Name = "ManyOpenLines",
            LayerId = largeLayer.Id
        });

        var smallDoc = CreateOpenPolylinesDocument(5, LaserOperationMode.Line, passes: 1);
        var profile = new MachineProfile { MaxSValue = 1000 };

        // Force exact O(N^2) on the 12k doc so the first rebuild stays in-flight until superseded.
        var generator = new ToolpathGenerator(new ToolpathLimits { MaxExactNearestNeighborPolylines = 12_000 });
        var secondApplied = new TaskCompletionSource<ToolpathJob?>(TaskCreationOptions.RunContinuationsAsynchronously);
        int limitErrorCount = 0;

        using var coordinator = new ToolpathOverlayCoordinator(
            generate: (doc, prof, ct) =>
            {
                if (!ReferenceEquals(doc, largeDoc))
                {
                    return generator.Generate(doc, prof, ct);
                }

                try
                {
                    return generator.Generate(doc, prof, ct);
                }
                finally
                {
                    firstExited.TrySetResult();
                }
            },
            dispatchToUi: action => action(),
            applyOverlay: job =>
            {
                if (job != null && job.Moves.Count(m => !m.IsTravel) == 5)
                {
                    secondApplied.TrySetResult(job);
                }
            },
            onLimitExceeded: (_, _) => Interlocked.Increment(ref limitErrorCount));

        coordinator.ScheduleRebuild(largeDoc, profile, reportLimitError: true);
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        coordinator.ScheduleRebuild(smallDoc, profile, reportLimitError: true);

        await firstExited.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        var applied = await secondApplied.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.NotNull(applied);
        Assert.Equal(5, applied!.Moves.Count(m => !m.IsTravel));
        Assert.Equal(0, Volatile.Read(ref limitErrorCount));
    }

    private sealed class SignalingPolylinesShape(List<Polyline2D> polylines, Action onEvaluate) : ShapeItem
    {
        public override List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05)
        {
            onEvaluate();
            return polylines;
        }

        public override ShapeItem CloneWithNewIds(bool preserveIds = false)
        {
            var clone = new SignalingPolylinesShape(new List<Polyline2D>(polylines), onEvaluate);
            CopyBasePropertiesTo(clone, preserveIds);
            return clone;
        }
    }

    private static List<Polyline2D> CreateOpenPolylines(int count)
    {
        var subPaths = new List<Polyline2D>(count);
        for (int i = 0; i < count; i++)
        {
            double x = (i % 300) * 1.5;
            double y = (i / 300) * 1.5;
            subPaths.Add(new Polyline2D(new[] { new Point2D(x, y), new Point2D(x + 1.0, y) }, isClosed: false));
        }

        return subPaths;
    }

    private static LaserDocument CreateOpenPolylinesDocument(int count, LaserOperationMode mode, int passes)
    {
        var doc = LaserDocument.CreateDefault();
        var layer = doc.Layers[0];
        layer.Mode = mode;
        layer.Passes = passes;
        layer.DashLengthMm = 3.0;
        layer.DashGapMm = 2.0;

        doc.Shapes.Add(new PathShape
        {
            Name = "ManyOpenLines",
            LayerId = layer.Id,
            SubPaths = CreateOpenPolylines(count)
        });

        return doc;
    }

    private static Polyline2D CreateSquare(double x, double y, double size) =>
        new(
            new[]
            {
                new Point2D(x, y),
                new Point2D(x + size, y),
                new Point2D(x + size, y + size),
                new Point2D(x, y + size)
            },
            isClosed: true);
}
