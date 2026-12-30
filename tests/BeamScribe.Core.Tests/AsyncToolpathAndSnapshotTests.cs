using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;
using Xunit;

namespace BeamScribe.Core.Tests;

public class AsyncToolpathAndSnapshotTests
{
    [Fact]
    public void LaserDocument_Clone_IsolatesShapesLayersAndMachineProfileFromMutations()
    {
        var doc = LaserDocument.CreateDefault();
        var layer = doc.Layers[0];
        layer.SpeedMmPerMin = 500;
        layer.PowerPercent = 75;
        layer.Passes = 2;

        var rect = new RectangleShape
        {
            Name = "Rect",
            LayerId = layer.Id,
            LocalWidth = 25,
            LocalHeight = 15,
            Transform = Matrix2D.CreateTranslation(10, 20)
        };
        var path = new PathShape
        {
            Name = "Path",
            LayerId = layer.Id,
            SubPaths = new List<Polyline2D>
            {
                new(new[] { new Point2D(0, 0), new Point2D(10, 0), new Point2D(10, 10) }, isClosed: true)
            }
        };
        var group = new GroupShape
        {
            Name = "Group",
            LayerId = layer.Id,
            Children = new List<ShapeItem> { rect, path }
        };
        doc.Shapes.Add(group);

        var profile = new MachineProfile
        {
            Name = "Baseline",
            MaxSValue = 1000,
            CurveToleranceMm = 0.05
        };

        var docSnapshot = doc.Clone();
        var profileSnapshot = profile.Clone();

        // Mutate every live object after taking the snapshot
        doc.OriginMode = OriginMode.CurrentPosition;
        doc.JobAnchor = AnchorPoint.Center;
        layer.SpeedMmPerMin = 1234;
        layer.PowerPercent = 10;
        layer.Passes = 5;
        layer.IsOutputEnabled = false;
        rect.LocalWidth = 999;
        rect.Transform = Matrix2D.CreateTranslation(300, 300);
        path.SubPaths[0] = new Polyline2D(
            new[] { new Point2D(0, 0), new Point2D(10, 0), new Point2D(10, 10), new Point2D(99, 99) },
            isClosed: true);
        doc.Shapes.Clear();
        profile.Name = "Mutated";
        profile.MaxSValue = 255;

        // Snapshot remains untouched
        Assert.Equal(OriginMode.AbsoluteCoords, docSnapshot.OriginMode);
        Assert.Equal(AnchorPoint.BottomLeft, docSnapshot.JobAnchor);
        Assert.Single(docSnapshot.Layers);
        Assert.Equal(500, docSnapshot.Layers[0].SpeedMmPerMin);
        Assert.Equal(75, docSnapshot.Layers[0].PowerPercent);
        Assert.Equal(2, docSnapshot.Layers[0].Passes);
        Assert.True(docSnapshot.Layers[0].IsOutputEnabled);
        Assert.Single(docSnapshot.Shapes);

        var clonedGroup = Assert.IsType<GroupShape>(docSnapshot.Shapes[0]);
        var clonedRect = Assert.IsType<RectangleShape>(clonedGroup.Children[0]);
        var clonedPath = Assert.IsType<PathShape>(clonedGroup.Children[1]);
        Assert.Equal(25, clonedRect.LocalWidth);
        Assert.Equal(Matrix2D.CreateTranslation(10, 20), clonedRect.Transform);
        Assert.Equal(3, clonedPath.SubPaths[0].Points.Count);
        Assert.Equal("Baseline", profileSnapshot.Name);
        Assert.Equal(1000, profileSnapshot.MaxSValue);
    }

    [Fact]
    public void ToolpathGenerator_Generate_HonorsCancellationToken()
    {
        var (doc, profile) = CreateBenchmark150ShapeDocument();
        var generator = new ToolpathGenerator();

        using var preCancelled = new CancellationTokenSource();
        preCancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => generator.Generate(doc, profile, preCancelled.Token));

        // Deterministic mid-run cancellation during leaf traversal inside a group
        using var midTraversalCts = new CancellationTokenSource();
        var midTraversalDoc = LaserDocument.CreateDefault();
        var layerId = midTraversalDoc.Layers[0].Id;

        var cancellingLeaf = new CallbackTestShape(() => midTraversalCts.Cancel())
        {
            Name = "CancellingLeaf",
            LayerId = layerId
        };
        var skippedLeaf = new CallbackTestShape()
        {
            Name = "SkippedLeaf",
            LayerId = layerId
        };
        midTraversalDoc.Shapes.Add(new GroupShape
        {
            Name = "Group",
            LayerId = layerId,
            Children = new List<ShapeItem> { cancellingLeaf, skippedLeaf }
        });

        Assert.Throws<OperationCanceledException>(() =>
            generator.Generate(midTraversalDoc, profile, midTraversalCts.Token));
        Assert.Equal(1, cancellingLeaf.EvaluationCount);
        Assert.Equal(0, skippedLeaf.EvaluationCount);

        // Deterministic mid-run cancellation after shape traversal, before layer processing
        using var preLayerCts = new CancellationTokenSource();
        var preLayerDoc = LaserDocument.CreateDefault();
        var singleCancellingShape = new CallbackTestShape(() => preLayerCts.Cancel())
        {
            Name = "SingleCancellingShape",
            LayerId = preLayerDoc.Layers[0].Id
        };
        preLayerDoc.Shapes.Add(singleCancellingShape);

        Assert.Throws<OperationCanceledException>(() =>
            generator.Generate(preLayerDoc, profile, preLayerCts.Token));
        Assert.Equal(1, singleCancellingShape.EvaluationCount);
    }

    private sealed class CallbackTestShape : ShapeItem
    {
        private readonly Action? _onEvaluate;

        public CallbackTestShape(Action? onEvaluate = null)
        {
            _onEvaluate = onEvaluate;
        }

        public int EvaluationCount { get; private set; }

        public override List<Polyline2D> GetLocalPolylines(double toleranceMm = 0.05)
        {
            EvaluationCount++;
            _onEvaluate?.Invoke();
            return new List<Polyline2D>
            {
                new(
                    new[]
                    {
                        new Point2D(0, 0),
                        new Point2D(10, 0),
                        new Point2D(10, 10),
                        new Point2D(0, 10)
                    },
                    isClosed: true)
            };
        }

        public override ShapeItem CloneWithNewIds(bool preserveIds = false)
        {
            var clone = new CallbackTestShape(_onEvaluate);
            CopyBasePropertiesTo(clone, preserveIds);
            return clone;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShapeItem_CloneWithNewIds_CopiesAllPropertiesAndIsolatesMutations(bool preserveIds)
    {
        var layerId = Guid.NewGuid();
        var transform = Matrix2D.Multiply(
            Matrix2D.CreateTranslation(12.5, -7.25),
            Matrix2D.CreateRotationDegrees(30, 0, 0));

        var line = new LineShape
        {
            Id = Guid.NewGuid(),
            Name = "CustomLine",
            LayerId = layerId,
            Transform = transform,
            IsVisible = false,
            IsLocked = true,
            X1 = 1.5,
            Y1 = 2.5,
            X2 = 15.0,
            Y2 = -4.0
        };

        var rect = new RectangleShape
        {
            Id = Guid.NewGuid(),
            Name = "CustomRect",
            LayerId = layerId,
            Transform = transform,
            IsVisible = false,
            IsLocked = true,
            LocalWidth = 73.5,
            LocalHeight = 41.25,
            CornerRadius = 6.5
        };

        var ellipse = new EllipseShape
        {
            Id = Guid.NewGuid(),
            Name = "CustomEllipse",
            LayerId = layerId,
            Transform = transform,
            IsVisible = false,
            IsLocked = true,
            LocalWidth = 64.0,
            LocalHeight = 28.5
        };

        var subPath = new Polyline2D(
            new[] { new Point2D(0, 0), new Point2D(12, 4), new Point2D(6, 15) },
            isClosed: true);
        var path = new PathShape
        {
            Id = Guid.NewGuid(),
            Name = "CustomPath",
            LayerId = layerId,
            Transform = transform,
            IsVisible = false,
            IsLocked = true,
            SubPaths = new List<Polyline2D> { subPath }
        };

        var text = new TextShape
        {
            Id = Guid.NewGuid(),
            Name = "CustomText",
            LayerId = layerId,
            Transform = transform,
            IsVisible = false,
            IsLocked = true,
            Text = "BeamScribe",
            FontFamily = "Consolas",
            FontSizeMm = 18.5,
            IsBold = true,
            IsItalic = true
        };

        var nestedChild = new RectangleShape
        {
            Id = Guid.NewGuid(),
            Name = "NestedChild",
            LayerId = layerId,
            Transform = Matrix2D.CreateTranslation(3, 4),
            IsVisible = false,
            IsLocked = true,
            LocalWidth = 11.0,
            LocalHeight = 9.0,
            CornerRadius = 1.5
        };
        var group = new GroupShape
        {
            Id = Guid.NewGuid(),
            Name = "CustomGroup",
            LayerId = layerId,
            Transform = transform,
            IsVisible = false,
            IsLocked = true,
            Children = new List<ShapeItem> { nestedChild }
        };

        var clonedLine = Assert.IsType<LineShape>(line.CloneWithNewIds(preserveIds));
        var clonedRect = Assert.IsType<RectangleShape>(rect.CloneWithNewIds(preserveIds));
        var clonedEllipse = Assert.IsType<EllipseShape>(ellipse.CloneWithNewIds(preserveIds));
        var clonedPath = Assert.IsType<PathShape>(path.CloneWithNewIds(preserveIds));
        var clonedText = Assert.IsType<TextShape>(text.CloneWithNewIds(preserveIds));
        var clonedGroup = Assert.IsType<GroupShape>(group.CloneWithNewIds(preserveIds));

        static void AssertBaseProperties(ShapeItem original, ShapeItem clone, bool expectedPreserveIds)
        {
            Assert.NotSame(original, clone);
            Assert.NotEqual(Guid.Empty, clone.Id);
            if (expectedPreserveIds)
            {
                Assert.Equal(original.Id, clone.Id);
            }
            else
            {
                Assert.NotEqual(original.Id, clone.Id);
            }

            Assert.Equal(original.Name, clone.Name);
            Assert.Equal(original.LayerId, clone.LayerId);
            Assert.Equal(original.Transform, clone.Transform);
            Assert.Equal(original.IsVisible, clone.IsVisible);
            Assert.Equal(original.IsLocked, clone.IsLocked);
        }

        AssertBaseProperties(line, clonedLine, preserveIds);
        Assert.Equal(1.5, clonedLine.X1);
        Assert.Equal(2.5, clonedLine.Y1);
        Assert.Equal(15.0, clonedLine.X2);
        Assert.Equal(-4.0, clonedLine.Y2);

        AssertBaseProperties(rect, clonedRect, preserveIds);
        Assert.Equal(73.5, clonedRect.LocalWidth);
        Assert.Equal(41.25, clonedRect.LocalHeight);
        Assert.Equal(6.5, clonedRect.CornerRadius);

        AssertBaseProperties(ellipse, clonedEllipse, preserveIds);
        Assert.Equal(64.0, clonedEllipse.LocalWidth);
        Assert.Equal(28.5, clonedEllipse.LocalHeight);

        AssertBaseProperties(path, clonedPath, preserveIds);
        Assert.NotSame(path.SubPaths, clonedPath.SubPaths);
        Assert.Single(clonedPath.SubPaths);
        Assert.Equal(subPath.Points, clonedPath.SubPaths[0].Points);
        Assert.Equal(subPath.IsClosed, clonedPath.SubPaths[0].IsClosed);

        AssertBaseProperties(text, clonedText, preserveIds);
        Assert.Equal("BeamScribe", clonedText.Text);
        Assert.Equal("Consolas", clonedText.FontFamily);
        Assert.Equal(18.5, clonedText.FontSizeMm);
        Assert.True(clonedText.IsBold);
        Assert.True(clonedText.IsItalic);

        AssertBaseProperties(group, clonedGroup, preserveIds);
        Assert.NotSame(group.Children, clonedGroup.Children);
        var clonedNestedChild = Assert.IsType<RectangleShape>(Assert.Single(clonedGroup.Children));
        AssertBaseProperties(nestedChild, clonedNestedChild, preserveIds);
        Assert.Equal(11.0, clonedNestedChild.LocalWidth);
        Assert.Equal(9.0, clonedNestedChild.LocalHeight);
        Assert.Equal(1.5, clonedNestedChild.CornerRadius);

        // Mutate originals and verify cloned instances remain isolated
        line.Name = "MutatedLine";
        line.Transform = Matrix2D.Identity;
        line.IsVisible = true;
        line.IsLocked = false;
        line.X1 = 999;

        rect.LocalWidth = 999;
        rect.LocalHeight = 888;
        rect.CornerRadius = 0;

        ellipse.LocalWidth = 777;
        ellipse.LocalHeight = 666;

        path.SubPaths.Clear();

        text.Text = "Changed";
        text.FontFamily = "Arial";
        text.FontSizeMm = 5;
        text.IsBold = false;
        text.IsItalic = false;

        nestedChild.LocalWidth = 555;
        group.Children.Clear();

        Assert.Equal("CustomLine", clonedLine.Name);
        Assert.Equal(transform, clonedLine.Transform);
        Assert.False(clonedLine.IsVisible);
        Assert.True(clonedLine.IsLocked);
        Assert.Equal(1.5, clonedLine.X1);

        Assert.Equal(73.5, clonedRect.LocalWidth);
        Assert.Equal(41.25, clonedRect.LocalHeight);
        Assert.Equal(6.5, clonedRect.CornerRadius);

        Assert.Equal(64.0, clonedEllipse.LocalWidth);
        Assert.Equal(28.5, clonedEllipse.LocalHeight);

        Assert.Single(clonedPath.SubPaths);

        Assert.Equal("BeamScribe", clonedText.Text);
        Assert.Equal("Consolas", clonedText.FontFamily);
        Assert.Equal(18.5, clonedText.FontSizeMm);
        Assert.True(clonedText.IsBold);
        Assert.True(clonedText.IsItalic);

        Assert.Single(clonedGroup.Children);
        Assert.Equal(11.0, clonedNestedChild.LocalWidth);
    }

    [Fact]
    public void GCodeEmitter_Emit_HonorsCancellationToken()
    {
        var doc = LaserDocument.CreateDefault();
        doc.Shapes.Add(new RectangleShape
        {
            LayerId = doc.Layers[0].Id,
            LocalWidth = 20,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(10, 10)
        });
        var profile = new MachineProfile();
        var job = new ToolpathGenerator().Generate(doc, profile, TestContext.Current.CancellationToken);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            GCodeEmitter.Emit(job, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, cts.Token));
    }

    [Fact]
    public async Task ToolpathOverlayCoordinator_RapidRebuilds_CancelsStaleBuildAndAppliesOnlyLatest()
    {
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondApplied = new TaskCompletionSource<ToolpathJob?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var appliedJobs = new ConcurrentQueue<ToolpathJob?>();
        int buildIndex = 0;

        var firstJob = new ToolpathJob { TotalCutDistanceMm = 111 };
        var secondJob = new ToolpathJob { TotalCutDistanceMm = 222 };

        using var coordinator = new ToolpathOverlayCoordinator(
            generate: (_, _, ct) =>
            {
                int current = Interlocked.Increment(ref buildIndex);
                if (current == 1)
                {
                    firstStarted.TrySetResult();
                    try
                    {
                        Task.Delay(TimeSpan.FromSeconds(10), ct).GetAwaiter().GetResult();
                    }
                    catch (OperationCanceledException)
                    {
                        firstCancelled.TrySetResult();
                        throw;
                    }
                    return firstJob;
                }

                ct.ThrowIfCancellationRequested();
                return secondJob;
            },
            dispatchToUi: action => action(),
            applyOverlay: job =>
            {
                appliedJobs.Enqueue(job);
                if (ReferenceEquals(job, secondJob))
                {
                    secondApplied.TrySetResult(job);
                }
            });

        var doc = LaserDocument.CreateDefault();
        var profile = new MachineProfile();

        coordinator.ScheduleRebuild(doc.Clone(), profile.Clone());
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        coordinator.ScheduleRebuild(doc.Clone(), profile.Clone());
        await firstCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var finalJob = await secondApplied.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Same(secondJob, finalJob);
        Assert.Single(appliedJobs);
        Assert.Same(secondJob, appliedJobs.TryDequeue(out var applied) ? applied : null);
    }

    [Fact]
    public async Task ToolpathOverlayCoordinator_Clear_CancelsInFlightAndDropsQueuedStaleResult()
    {
        var queuedUiCallbacks = new ConcurrentQueue<Action>();
        var firstDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var applied = new List<ToolpathJob?>();
        var staleJob = new ToolpathJob { TotalCutDistanceMm = 999 };

        using var coordinator = new ToolpathOverlayCoordinator(
            generate: (_, _, _) => staleJob,
            dispatchToUi: action =>
            {
                queuedUiCallbacks.Enqueue(action);
                firstDone.TrySetResult();
            },
            applyOverlay: job => applied.Add(job));

        var doc = LaserDocument.CreateDefault();
        var profile = new MachineProfile();

        coordinator.ScheduleRebuild(doc.Clone(), profile.Clone());
        await firstDone.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        // User toggles ShowToolpathOverlay off before the queued dispatcher callback runs
        coordinator.Clear();
        Assert.Single(applied);
        Assert.Null(applied[0]);

        // Now drain the previously queued stale dispatcher callback; it must be ignored
        while (queuedUiCallbacks.TryDequeue(out var cb))
        {
            cb();
        }

        Assert.Single(applied);
        Assert.Null(applied[0]);
    }

    [Fact]
    public async Task ToolpathOverlayCoordinator_Dispose_CancelsInFlightAndPreventsPostDisposalCallbacks()
    {
        var queuedUiCallbacks = new ConcurrentQueue<Action>();
        var buildQueued = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int applyCount = 0;

        var coordinator = new ToolpathOverlayCoordinator(
            generate: (_, _, _) => new ToolpathJob(),
            dispatchToUi: action =>
            {
                queuedUiCallbacks.Enqueue(action);
                buildQueued.TrySetResult();
            },
            applyOverlay: _ => Interlocked.Increment(ref applyCount));

        coordinator.ScheduleRebuild(LaserDocument.CreateDefault(), new MachineProfile());
        await buildQueued.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        coordinator.Dispose();

        while (queuedUiCallbacks.TryDequeue(out var cb))
        {
            cb();
        }

        Assert.Equal(0, Volatile.Read(ref applyCount));
    }

    [Fact]
    public async Task Benchmark150ShapeDocument_AsyncSnapshotGeneration_MatchesBaselineByteForByte()
    {
        var (doc, profile) = CreateBenchmark150ShapeDocument();
        var generator = new ToolpathGenerator();

        // Baseline synchronous generation
        var baselineJob = generator.Generate(doc, profile, TestContext.Current.CancellationToken);
        var baselineGCode = GCodeEmitter.Emit(baselineJob, profile, doc.OriginMode, doc.JobAnchor, TestContext.Current.CancellationToken);

        // Snapshot + background Task.Run generation
        var docSnapshot = doc.Clone();
        var profileSnapshot = profile.Clone();

        // Mutate live document while background task runs to prove snapshot isolation
        var asyncTask = Task.Run(() =>
        {
            var job = generator.Generate(docSnapshot, profileSnapshot, CancellationToken.None);
            var gcode = GCodeEmitter.Emit(job, profileSnapshot, docSnapshot.OriginMode, docSnapshot.JobAnchor, CancellationToken.None);
            return (job, gcode);
        });

        doc.Shapes.Clear();
        doc.Layers[0].Passes = 99;
        profile.MaxSValue = 1;

        var (asyncJob, asyncGCode) = await asyncTask;

        Assert.True(baselineJob.Moves.Count > 10_000);
        Assert.Equal(baselineJob.Moves.Count, asyncJob.Moves.Count);
        Assert.Equal(baselineJob.Bounds, asyncJob.Bounds);
        Assert.Equal(baselineJob.TotalCutDistanceMm, asyncJob.TotalCutDistanceMm, 6);
        Assert.Equal(baselineJob.TotalTravelDistanceMm, asyncJob.TotalTravelDistanceMm, 6);
        Assert.Equal(baselineJob.EstimatedDuration, asyncJob.EstimatedDuration);
        Assert.Equal(baselineJob.Warnings, asyncJob.Warnings);

        for (int i = 0; i < baselineJob.Moves.Count; i++)
        {
            Assert.Equal(baselineJob.Moves[i], asyncJob.Moves[i]);
        }

        Assert.Equal(baselineGCode.Count, asyncGCode.Count);
        // Line 0 is the timestamp comment; compare lines 1..end byte-for-byte
        Assert.StartsWith("; Generated by BeamScribe (", asyncGCode[0], StringComparison.Ordinal);
        for (int i = 1; i < baselineGCode.Count; i++)
        {
            Assert.Equal(baselineGCode[i], asyncGCode[i]);
        }
    }

    private static (LaserDocument Document, MachineProfile Profile) CreateBenchmark150ShapeDocument()
    {
        var doc = new LaserDocument
        {
            OriginMode = OriginMode.AbsoluteCoords,
            JobAnchor = AnchorPoint.BottomLeft
        };

        var lineLayer = new LaserLayer
        {
            Name = "00 - Cut",
            Order = 0,
            Mode = LaserOperationMode.Line,
            SpeedMmPerMin = 600,
            PowerPercent = 90,
            Passes = 3
        };
        var fillLayer = new LaserLayer
        {
            Name = "01 - Fill",
            Order = 1,
            Mode = LaserOperationMode.Fill,
            SpeedMmPerMin = 1800,
            PowerPercent = 50,
            Passes = 2,
            HatchIntervalMm = 0.25,
            OverscanMm = 2.0
        };
        doc.Layers.Add(lineLayer);
        doc.Layers.Add(fillLayer);

        // 100 3-pass Line octagons
        for (int i = 0; i < 100; i++)
        {
            double cx = 15 + (i % 10) * 35;
            double cy = 15 + (i / 10) * 35;
            var pts = new List<Point2D>(8);
            for (int v = 0; v < 8; v++)
            {
                double a = 2.0 * Math.PI * v / 8.0;
                pts.Add(new Point2D(cx + 8.0 * Math.Cos(a), cy + 8.0 * Math.Sin(a)));
            }
            doc.Shapes.Add(new PathShape
            {
                Name = $"Octagon_{i}",
                LayerId = lineLayer.Id,
                SubPaths = new List<Polyline2D> { new(pts, isClosed: true) }
            });
        }

        // 50 2-pass Fill squares
        for (int i = 0; i < 50; i++)
        {
            double x = 10 + (i % 10) * 35;
            double y = 10 + (i / 10) * 35;
            doc.Shapes.Add(new RectangleShape
            {
                Name = $"FillSquare_{i}",
                LayerId = fillLayer.Id,
                LocalWidth = 10,
                LocalHeight = 10,
                Transform = Matrix2D.CreateTranslation(x, y)
            });
        }

        var profile = new MachineProfile
        {
            WorkAreaWidthMm = 400,
            WorkAreaHeightMm = 400,
            MaxSValue = 1000,
            UseCompactGCode = true
        };

        return (doc, profile);
    }
}
