using System;
using System.Globalization;
using System.IO;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;
using Xunit;

namespace BeamScribe.Core.Tests;

public class ToolpathLimitsTests
{
    [Fact]
    public void VerificationCheck1_ExcessivePassesJson_IsRejectedOnDeserialize()
    {
        const string json = """{"Layers":[{"Id":"11111111-1111-1111-1111-111111111111","Mode":"Line","Passes":50000,"IsVisible":true,"IsOutputEnabled":true}],"Shapes":[{"$type":"line","LayerId":"11111111-1111-1111-1111-111111111111","X1":0,"Y1":0,"X2":10,"Y2":0,"IsVisible":true}]}""";

        var ex = Assert.Throws<InvalidDataException>(() => LaserDocument.DeserializeFromJson(json));
        Assert.Contains("passes", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void VerificationCheck2_ExcessiveHatchScanlinesJson_IsRejectedBeforeAllocatingScanlines()
    {
        const string json = """{"Layers":[{"Id":"22222222-2222-2222-2222-222222222222","Mode":"Fill","Passes":1,"HatchIntervalMm":0.02,"OverscanMm":0,"IsVisible":true,"IsOutputEnabled":true}],"Shapes":[{"$type":"rect","LayerId":"22222222-2222-2222-2222-222222222222","LocalWidth":10,"LocalHeight":1200,"IsVisible":true}]}""";

        var doc = LaserDocument.DeserializeFromJson(json);
        var profile = new MachineProfile();

        var ex = Assert.Throws<ToolpathLimitExceededException>(() => new ToolpathGenerator().Generate(doc, profile, TestContext.Current.CancellationToken));
        Assert.Equal(nameof(ToolpathLimits.MaxScanlinesPerLayer), ex.LimitName);
    }

    [Fact]
    public void VerificationCheck3_ExcessiveDashedPathJson_IsRejectedBeforeAllocatingDashes()
    {
        const string json = """{"Layers":[{"Id":"33333333-3333-3333-3333-333333333333","Mode":"Dashed","Passes":1,"DashLengthMm":0.1,"DashGapMm":0.1,"IsVisible":true,"IsOutputEnabled":true}],"Shapes":[{"$type":"line","LayerId":"33333333-3333-3333-3333-333333333333","X1":0,"Y1":0,"X2":12000,"Y2":0,"IsVisible":true}]}""";

        var doc = LaserDocument.DeserializeFromJson(json);
        var profile = new MachineProfile();

        var ex = Assert.Throws<ToolpathLimitExceededException>(() => new ToolpathGenerator().Generate(doc, profile, TestContext.Current.CancellationToken));
        Assert.Equal(nameof(ToolpathLimits.MaxDashesPerPolyline), ex.LimitName);
    }

    [Theory]
    [InlineData(50_000)]
    [InlineData(int.MaxValue)]
    public void ToolpathGenerator_DirectExcessivePasses_ThrowsToolpathLimitExceededException(int passes)
    {
        var doc = LaserDocument.CreateDefault();
        doc.Layers[0].Passes = passes;
        doc.Shapes.Add(new LineShape
        {
            LayerId = doc.Layers[0].Id,
            X1 = 0,
            Y1 = 0,
            X2 = 10,
            Y2 = 0
        });

        var ex = Assert.Throws<ToolpathLimitExceededException>(() => new ToolpathGenerator().Generate(doc, new MachineProfile(), TestContext.Current.CancellationToken));
        Assert.Equal(nameof(ToolpathLimits.MaxPasses), ex.LimitName);
    }

    [Fact]
    public void ToolpathGenerator_TotalMoveBudgetExceeded_ThrowsToolpathLimitExceededException()
    {
        var doc = LaserDocument.CreateDefault();
        doc.Layers[0].Mode = LaserOperationMode.Line;
        doc.Layers[0].Passes = 10;
        doc.Shapes.Add(new RectangleShape
        {
            LayerId = doc.Layers[0].Id,
            LocalWidth = 20,
            LocalHeight = 20
        });

        var strictLimits = new ToolpathLimits { MaxTotalMovesPerJob = 10 };
        var ex = Assert.Throws<ToolpathLimitExceededException>(() => new ToolpathGenerator(strictLimits).Generate(doc, new MachineProfile(), TestContext.Current.CancellationToken));
        Assert.Equal(nameof(ToolpathLimits.MaxTotalMovesPerJob), ex.LimitName);
    }

    [Fact]
    public void HatchFillGenerator_OversizedHeightAtMinInterval_ThrowsBeforeAllocatingScanlines()
    {
        var rect = new Polyline2D(new[]
        {
            new Point2D(0, 0),
            new Point2D(10, 0),
            new Point2D(10, 1200),
            new Point2D(0, 1200)
        }, isClosed: true);

        var layer = new LaserLayer
        {
            Mode = LaserOperationMode.Fill,
            HatchIntervalMm = 0.02,
            OverscanMm = 0
        };
        var head = Point2D.Zero;

        var ex = Assert.Throws<ToolpathLimitExceededException>(() =>
            HatchFillGenerator.GenerateHatchMoves(new[] { rect }, layer, new MachineProfile(), ref head, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(nameof(ToolpathLimits.MaxScanlinesPerLayer), ex.LimitName);
    }

    [Theory]
    [InlineData(double.NaN, 0)]
    [InlineData(double.PositiveInfinity, 0)]
    [InlineData(double.NegativeInfinity, 0)]
    [InlineData(1e16, 0)]
    [InlineData(200_000, 0)]
    public void HatchFillGenerator_NonFiniteOrOverflowCoordinates_RejectedBeforeClipper(double badX, double badY)
    {
        var poly = new Polyline2D(new[]
        {
            new Point2D(0, 0),
            new Point2D(badX, badY),
            new Point2D(10, 10)
        }, isClosed: true);

        var layer = new LaserLayer
        {
            Mode = LaserOperationMode.Fill,
            HatchIntervalMm = 1.0
        };
        var head = Point2D.Zero;

        var ex = Assert.Throws<ToolpathLimitExceededException>(() =>
            HatchFillGenerator.GenerateHatchMoves(new[] { poly }, layer, new MachineProfile(), ref head, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(nameof(ToolpathLimits.MaxCoordinateMm), ex.LimitName);
    }

    [Fact]
    public void DashedPathGenerator_HugeEdgeLen1e16_TerminatesImmediatelyWithException()
    {
        var line = new Polyline2D(new[] { new Point2D(0, 0), new Point2D(1e16, 0) }, isClosed: false);

        var ex = Assert.Throws<ToolpathLimitExceededException>(() =>
            DashedPathGenerator.SplitIntoDashes(line, dashLengthMm: 0.1, dashGapMm: 0.1));
        Assert.Equal(nameof(ToolpathLimits.MaxCoordinateMm), ex.LimitName);
    }

    [Fact]
    public void DashedPathGenerator_12000MmLineAtMinDashAndGap_ThrowsBeforeAllocatingDashes()
    {
        var line = new Polyline2D(new[] { new Point2D(0, 0), new Point2D(12_000, 0) }, isClosed: false);

        var ex = Assert.Throws<ToolpathLimitExceededException>(() =>
            DashedPathGenerator.SplitIntoDashes(line, dashLengthMm: 0.1, dashGapMm: 0.1));
        Assert.Equal(nameof(ToolpathLimits.MaxDashesPerPolyline), ex.LimitName);
    }

    [Theory]
    [InlineData(double.NaN, 1.0)]
    [InlineData(double.PositiveInfinity, 1.0)]
    [InlineData(1.0, double.NaN)]
    [InlineData(1.0, double.PositiveInfinity)]
    public void DashedPathGenerator_NonFiniteParameters_AreRejected(double dashLen, double dashGap)
    {
        var line = new Polyline2D(new[] { new Point2D(0, 0), new Point2D(10, 0) }, isClosed: false);

        Assert.Throws<ToolpathLimitExceededException>(() =>
            DashedPathGenerator.SplitIntoDashes(line, dashLen, dashGap));
    }

    [Fact]
    public void CuttingPreset_ApplyTo_EnforcesSameUpperAndLowerBoundsAsToolpathLimits()
    {
        var preset = new CuttingPreset
        {
            SpeedMmPerMin = 1e308,
            Passes = 50_000,
            HatchIntervalMm = 0.001,
            DashLengthMm = 0.01,
            DashGapMm = -5.0,
            OverscanMm = 99_999.0,
            KerfOffsetMm = 50_000.0
        };

        var layer = new LaserLayer();
        preset.ApplyTo(layer);

        Assert.Equal(ToolpathLimits.DefaultMaxSpeedMmPerMin, layer.SpeedMmPerMin);
        Assert.Equal(ToolpathLimits.DefaultMaxPasses, layer.Passes);
        Assert.Equal(ToolpathLimits.MinHatchIntervalMm, layer.HatchIntervalMm);
        Assert.Equal(ToolpathLimits.MinDashLengthMm, layer.DashLengthMm);
        Assert.Equal(ToolpathLimits.MinDashGapMm, layer.DashGapMm);
        Assert.Equal(ToolpathLimits.DefaultMaxOverscanMm, layer.OverscanMm);
        Assert.Equal(ToolpathLimits.DefaultMaxKerfOffsetMm, layer.KerfOffsetMm);
    }

    [Fact]
    public void LaserDocument_DeserializeFromJson_PreservesLowerBoundClampsForValidProjects()
    {
        const string json = """{"Layers":[{"Id":"44444444-4444-4444-4444-444444444444","Mode":"Dashed","SpeedMmPerMin":0,"Passes":0,"HatchIntervalMm":0.001,"DashLengthMm":0.01,"DashGapMm":-1,"OverscanMm":-2,"IsVisible":true,"IsOutputEnabled":true}],"Shapes":[]}""";

        var doc = LaserDocument.DeserializeFromJson(json);

        Assert.Single(doc.Layers);
        Assert.Equal(ToolpathLimits.MinSpeedMmPerMin, doc.Layers[0].SpeedMmPerMin);
        Assert.Equal(ToolpathLimits.MinPasses, doc.Layers[0].Passes);
        Assert.Equal(ToolpathLimits.MinHatchIntervalMm, doc.Layers[0].HatchIntervalMm);
        Assert.Equal(ToolpathLimits.MinDashLengthMm, doc.Layers[0].DashLengthMm);
        Assert.Equal(ToolpathLimits.MinDashGapMm, doc.Layers[0].DashGapMm);
        Assert.Equal(ToolpathLimits.MinOverscanMm, doc.Layers[0].OverscanMm);
    }

    [Theory]
    [InlineData("""{"SchemaVersion":1,"Layers":[{"Name":"Cut"}],"Shapes":[null]}""")]
    [InlineData("""{"SchemaVersion":1,"Layers":[{"Name":"Cut"}],"Shapes":null}""")]
    [InlineData("""{"SchemaVersion":1,"Layers":[{"Name":"Cut"}],"Shapes":[{"$type":"group","Children":[null]}]}""")]
    [InlineData("""{"SchemaVersion":1,"Layers":[{"Name":"Cut"}],"Shapes":[{"$type":"path","SubPaths":[null]}]}""")]
    [InlineData("""{"SchemaVersion":1,"Layers":[{"Name":"Cut"}],"Shapes":[{"$type":"path","SubPaths":[{"Points":null}]}]}""")]
    [InlineData("""{"SchemaVersion":1,"Layers":null,"Shapes":[]}""")]
    [InlineData("""{"SchemaVersion":1,"Layers":[{"Name":"Cut","SpeedMmPerMin":1e308}],"Shapes":[]}""")]
    public void LaserDocument_DeserializeFromJson_RejectsNullCollectionsShapesAndExcessiveSpeed(string json)
    {
        Assert.Throws<InvalidDataException>(() => LaserDocument.DeserializeFromJson(json));
    }

    [Theory]
    [InlineData(1e308)]
    [InlineData(100_000.1)]
    public void ToolpathLimits_ValidateLayerForToolpath_RejectsExcessiveSpeed(double speed)
    {
        var layer = new LaserLayer
        {
            Name = "Fast",
            SpeedMmPerMin = speed
        };

        var ex = Assert.Throws<ToolpathLimitExceededException>(() => ToolpathLimits.Default.ValidateLayerForToolpath(layer));
        Assert.Equal(nameof(ToolpathLimits.MaxSpeedMmPerMin), ex.LimitName);
    }

    [Fact]
    public void ToolpathGenerator_Generate_RejectsExcessiveLayerSpeed()
    {
        var doc = LaserDocument.CreateDefault();
        doc.Layers[0].SpeedMmPerMin = 1e308;
        doc.Shapes.Add(new LineShape
        {
            LayerId = doc.Layers[0].Id,
            X1 = 0,
            Y1 = 0,
            X2 = 10,
            Y2 = 0
        });

        var ex = Assert.Throws<ToolpathLimitExceededException>(() => new ToolpathGenerator().Generate(doc, new MachineProfile(), TestContext.Current.CancellationToken));
        Assert.Equal(nameof(ToolpathLimits.MaxSpeedMmPerMin), ex.LimitName);
    }

    [Fact]
    public void LaserDocument_DeserializeFromJson_AllowsHighSpeedUpToLimitEmptyCollectionsAndNestedGroups()
    {
        const string emptyJson = """{"SchemaVersion":1,"Layers":[],"Shapes":[]}""";
        var emptyDoc = LaserDocument.DeserializeFromJson(emptyJson);
        Assert.Single(emptyDoc.Layers);
        Assert.Empty(emptyDoc.Shapes);

        const string highSpeedJson = """{"SchemaVersion":1,"Layers":[{"Id":"55555555-5555-5555-5555-555555555555","Name":"FastEngrave","SpeedMmPerMin":100000}],"Shapes":[{"$type":"group","Children":[{"$type":"group","Children":[{"$type":"line","LayerId":"55555555-5555-5555-5555-555555555555","X1":0,"Y1":0,"X2":10,"Y2":0}]}]}]}""";
        var doc = LaserDocument.DeserializeFromJson(highSpeedJson);
        Assert.Equal(100_000, doc.Layers[0].SpeedMmPerMin);
        var job = new ToolpathGenerator().Generate(doc, new MachineProfile(), TestContext.Current.CancellationToken);
        Assert.NotEmpty(job.Moves);
    }

    [Fact]
    public void LaserDocument_ValidateShapes_RejectsExcessiveGroupNestingDepth()
    {
        GroupShape root = new();
        GroupShape current = root;
        for (int i = 0; i <= LaserDocument.MaxShapeNestingDepth; i++)
        {
            var next = new GroupShape();
            current.Children.Add(next);
            current = next;
        }

        Assert.Throws<InvalidDataException>(() => LaserDocument.ValidateShapes(new() { root }));
    }

    [Fact]
    public void GCodeEmitter_Emit_ClampsExtremeFeedRateAndNeverEmitsScientificNotation()
    {
        var job = new ToolpathJob
        {
            Bounds = new Rect2D(0, 0, 10, 0)
        };
        job.Moves.Add(new ToolpathMove(
            new Point2D(0, 0),
            new Point2D(10, 0),
            IsTravel: false,
            IsOverscan: false,
            FeedRate: 1e308,
            PowerS: 500,
            LayerId: Guid.NewGuid()));

        var lines = GCodeEmitter.Emit(job, new MachineProfile(), OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);

        Assert.Contains(lines, l => l.Contains("F100000", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains("E+", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(500.0, 500.0)]
    [InlineData(0.0, ToolpathLimits.MinSpeedMmPerMin)]
    [InlineData(-100.0, ToolpathLimits.MinSpeedMmPerMin)]
    [InlineData(1e308, ToolpathLimits.DefaultMaxSpeedMmPerMin)]
    [InlineData(double.NaN, 600.0)]
    [InlineData(double.PositiveInfinity, 600.0)]
    public void ToolpathLimits_ClampSpeedMmPerMin_BoundsAndHandlesNonFiniteValues(double input, double expected)
    {
        Assert.Equal(expected, ToolpathLimits.ClampSpeedMmPerMin(input));
    }

    [Fact]
    public void ToolpathGenerator_ExtremeDurationPayload_ClampsToMaxValueWithoutOverflow()
    {
        const string layerId = "66666666-6666-6666-6666-666666666666";
        var points = new string[551];
        for (int i = 0; i < points.Length; i++)
        {
            points[i] = (i & 1) == 0
                ? """{"X":-100000,"Y":-100000}"""
                : """{"X":100000,"Y":100000}""";
        }

        string json = $$"""{"SchemaVersion":1,"Layers":[{"Id":"{{layerId}}","Name":"ExtremeSlow","Mode":"Line","SpeedMmPerMin":1.0,"Passes":100,"IsVisible":true,"IsOutputEnabled":true}],"Shapes":[{"$type":"path","LayerId":"{{layerId}}","IsVisible":true,"SubPaths":[{"Points":[{{string.Join(",", points)}}],"IsClosed":false}]}]}""";

        LaserDocument doc = LaserDocument.DeserializeFromJson(json);
        ToolpathJob job = new ToolpathGenerator().Generate(doc, new MachineProfile(), TestContext.Current.CancellationToken);

        Assert.Equal(TimeSpan.MaxValue, job.EstimatedDuration);
        Assert.Contains(job.Warnings, w => w.Contains("clamped", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.NaN)]
    public void EstimateDurationFromMinutes_ZeroNegativeOrNaN_ReturnsZeroWithoutClamping(double totalMinutes)
    {
        TimeSpan duration = ToolpathGenerator.EstimateDurationFromMinutes(totalMinutes, out bool wasClamped);

        Assert.Equal(TimeSpan.Zero, duration);
        Assert.False(wasClamped);
    }

    [Fact]
    public void EstimateDurationFromMinutes_NormalDuration_MatchesTimeSpanFromMinutes()
    {
        TimeSpan duration = ToolpathGenerator.EstimateDurationFromMinutes(12.5, out bool wasClamped);

        Assert.Equal(TimeSpan.FromMinutes(12.5 * 1.12), duration);
        Assert.False(wasClamped);
    }

    [Fact]
    public void EstimateDurationFromMinutes_OverflowAndBoundaryValues_NeverThrow()
    {
        double maxUnscaled = TimeSpan.MaxValue.TotalMinutes / 1.12;

        TimeSpan infDuration = ToolpathGenerator.EstimateDurationFromMinutes(double.PositiveInfinity, out bool infClamped);
        Assert.Equal(TimeSpan.MaxValue, infDuration);
        Assert.True(infClamped);

        TimeSpan maxDoubleDuration = ToolpathGenerator.EstimateDurationFromMinutes(double.MaxValue, out bool maxDoubleClamped);
        Assert.Equal(TimeSpan.MaxValue, maxDoubleDuration);
        Assert.True(maxDoubleClamped);

        TimeSpan atMaxDuration = ToolpathGenerator.EstimateDurationFromMinutes(maxUnscaled, out bool atMaxClamped);
        Assert.True(atMaxDuration > TimeSpan.Zero);
        Assert.True(atMaxDuration <= TimeSpan.MaxValue);
        if (atMaxDuration == TimeSpan.MaxValue)
        {
            Assert.True(atMaxClamped);
        }

        TimeSpan justBelowDuration = ToolpathGenerator.EstimateDurationFromMinutes(Math.BitDecrement(maxUnscaled), out _);
        Assert.True(justBelowDuration > TimeSpan.Zero);
        Assert.True(justBelowDuration <= TimeSpan.MaxValue);

        TimeSpan justAboveDuration = ToolpathGenerator.EstimateDurationFromMinutes(Math.BitIncrement(maxUnscaled), out bool justAboveClamped);
        Assert.Equal(TimeSpan.MaxValue, justAboveDuration);
        Assert.True(justAboveClamped);
    }

    [Fact]
    public void ToolpathGenerator_MultiRectangleFillExceedingMoveBudget_ThrowsInsidePrepareHatchPlan()
    {
        string bsprojJson = BuildMultiRectangleFillProjectJson(rectangleCount: 400, heightMm: 100.0, hatchIntervalMm: 0.02, overscanMm: 0.0);
        LaserDocument loadedDoc = LaserDocument.DeserializeFromJson(bsprojJson);

        var ex = Assert.Throws<ToolpathLimitExceededException>(() =>
            new ToolpathGenerator(ToolpathLimits.Default).Generate(loadedDoc, new MachineProfile(), TestContext.Current.CancellationToken));

        Assert.Equal(nameof(ToolpathLimits.MaxTotalMovesPerJob), ex.LimitName);
        Assert.NotNull(ex.StackTrace);
        Assert.Contains(nameof(HatchFillGenerator.PrepareHatchPlan), ex.StackTrace, StringComparison.Ordinal);
        Assert.DoesNotContain("EmitMovesInto", ex.StackTrace, StringComparison.Ordinal);
    }

    [Fact]
    public void HatchFillGenerator_TightMaxMovesOnDenseMultiRectangleFill_ThrowsInsidePrepareHatchPlanWithBoundedAllocation()
    {
        string bsprojJson = BuildMultiRectangleFillProjectJson(rectangleCount: 400, heightMm: 100.0, hatchIntervalMm: 0.02, overscanMm: 0.0);
        LaserDocument loadedDoc = LaserDocument.DeserializeFromJson(bsprojJson);
        var profile = new MachineProfile();
        var closedPolys = loadedDoc.Shapes
            .SelectMany(s => s.GetCachedWorldPolylines(s.Transform, profile.CurveToleranceMm))
            .Where(p => p.IsClosed && p.Points.Count >= 3)
            .ToList();

        var headPos = Point2D.Zero;
        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();

        var ex = Assert.Throws<ToolpathLimitExceededException>(() =>
            HatchFillGenerator.GenerateHatchMoves(closedPolys, loadedDoc.Layers[0], profile, ref headPos, ToolpathLimits.Default, maxMoves: 1_000, cancellationToken: TestContext.Current.CancellationToken));

        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;

        Assert.Equal(nameof(ToolpathLimits.MaxTotalMovesPerJob), ex.LimitName);
        Assert.NotNull(ex.StackTrace);
        Assert.Contains(nameof(HatchFillGenerator.PrepareHatchPlan), ex.StackTrace, StringComparison.Ordinal);
        Assert.DoesNotContain("EmitMovesInto", ex.StackTrace, StringComparison.Ordinal);
        Assert.True(
            allocatedBytes < 50L * 1024 * 1024,
            $"Expected allocation well under 50 MB when failing fast in PrepareHatchPlan, but allocated {allocatedBytes / (1024.0 * 1024.0):F2} MB.");
    }

    [Fact]
    public void ToolpathGenerator_MultiPassAndOverscanFillExceedingMoveBudget_ThrowsInsidePrepareHatchPlan()
    {
        var doc = LaserDocument.CreateDefault();
        doc.Layers[0].Mode = LaserOperationMode.Fill;
        doc.Layers[0].Passes = 10;
        doc.Layers[0].HatchIntervalMm = 1.0;
        doc.Layers[0].OverscanMm = 2.0; // minMovesPerSegment = 3, * 10 passes = 30 moves/segment
        doc.Shapes.Add(new RectangleShape
        {
            LayerId = doc.Layers[0].Id,
            LocalWidth = 20,
            LocalHeight = 100 // 100 scanlines -> 100 segments -> at least 3,000 moves
        });

        var strictLimits = new ToolpathLimits { MaxTotalMovesPerJob = 2_000 };
        var ex = Assert.Throws<ToolpathLimitExceededException>(() =>
            new ToolpathGenerator(strictLimits).Generate(doc, new MachineProfile(), TestContext.Current.CancellationToken));

        Assert.Equal(nameof(ToolpathLimits.MaxTotalMovesPerJob), ex.LimitName);
        Assert.NotNull(ex.StackTrace);
        Assert.Contains(nameof(HatchFillGenerator.PrepareHatchPlan), ex.StackTrace, StringComparison.Ordinal);
        Assert.DoesNotContain("EmitMovesInto", ex.StackTrace, StringComparison.Ordinal);
    }

    [Fact]
    public void ToolpathGenerator_ExistingMovesFromPreviousLayerCountTowardFillPrepareBudget()
    {
        var doc = LaserDocument.CreateDefault();
        var lineLayer = doc.Layers[0];
        lineLayer.Mode = LaserOperationMode.Line;
        lineLayer.Order = 0;
        lineLayer.Passes = 5;
        doc.Shapes.Add(new RectangleShape
        {
            LayerId = lineLayer.Id,
            LocalWidth = 10,
            LocalHeight = 10
        }); // 5 passes * 4 cut moves = 20 moves (+ initial travel = 21 moves)

        var fillLayer = new LaserLayer
        {
            Name = "Fill",
            Mode = LaserOperationMode.Fill,
            Order = 1,
            Passes = 1,
            HatchIntervalMm = 1.0,
            OverscanMm = 0.0
        };
        doc.Layers.Add(fillLayer);
        doc.Shapes.Add(new RectangleShape
        {
            LayerId = fillLayer.Id,
            LocalWidth = 10,
            LocalHeight = 30 // 30 segments -> at least 30 burn moves; 21 + 30 > 45
        });

        var strictLimits = new ToolpathLimits { MaxTotalMovesPerJob = 45 };
        var ex = Assert.Throws<ToolpathLimitExceededException>(() =>
            new ToolpathGenerator(strictLimits).Generate(doc, new MachineProfile(), TestContext.Current.CancellationToken));

        Assert.Equal(nameof(ToolpathLimits.MaxTotalMovesPerJob), ex.LimitName);
        Assert.NotNull(ex.StackTrace);
        Assert.Contains(nameof(HatchFillGenerator.PrepareHatchPlan), ex.StackTrace, StringComparison.Ordinal);
        Assert.DoesNotContain("EmitMovesInto", ex.StackTrace, StringComparison.Ordinal);
    }

    [Fact]
    public void HatchFillGenerator_ValidFillAtExactMoveBudget_ProducesIdenticalMoves()
    {
        var rect = new Polyline2D(new[]
        {
            new Point2D(0, 0),
            new Point2D(20, 0),
            new Point2D(20, 10),
            new Point2D(0, 10)
        }, isClosed: true);

        var layer = new LaserLayer
        {
            Mode = LaserOperationMode.Fill,
            HatchIntervalMm = 1.0,
            OverscanMm = 2.0
        };
        var profile = new MachineProfile();

        var headDefault = Point2D.Zero;
        var defaultMoves = HatchFillGenerator.GenerateHatchMoves(new[] { rect }, layer, profile, ref headDefault, cancellationToken: TestContext.Current.CancellationToken);

        var headExact = Point2D.Zero;
        var exactBudgetMoves = HatchFillGenerator.GenerateHatchMoves(new[] { rect }, layer, profile, ref headExact, ToolpathLimits.Default, maxMoves: defaultMoves.Count, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(defaultMoves, exactBudgetMoves);
        Assert.Equal(headDefault, headExact);
    }

    [Theory]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
    [InlineData("de-DE")]
    public void ValidateScanlineCountAndDashCount_FormatCountsWithInvariantCultureAcrossLocales(string cultureName)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);

            var scanlineEx = Assert.Throws<ToolpathLimitExceededException>(() =>
                ToolpathLimits.Default.ValidateScanlineCount(60_000.4, "Engrave"));
            Assert.Equal(nameof(ToolpathLimits.MaxScanlinesPerLayer), scanlineEx.LimitName);
            Assert.Contains("requires 60000 hatch scanlines", scanlineEx.Message, StringComparison.Ordinal);

            var dashEx = Assert.Throws<ToolpathLimitExceededException>(() =>
                ToolpathLimits.Default.ValidateDashCount(75_000.4));
            Assert.Equal(nameof(ToolpathLimits.MaxDashesPerPolyline), dashEx.LimitName);
            Assert.Contains("requires 75000 dashes", dashEx.Message, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    private static string BuildMultiRectangleFillProjectJson(
        int rectangleCount,
        double heightMm,
        double hatchIntervalMm,
        double overscanMm)
    {
        var doc = LaserDocument.CreateDefault();
        var layer = doc.Layers[0];
        layer.Name = "DenseFill";
        layer.Mode = LaserOperationMode.Fill;
        layer.Passes = 1;
        layer.HatchIntervalMm = hatchIntervalMm;
        layer.OverscanMm = overscanMm;

        for (int i = 0; i < rectangleCount; i++)
        {
            doc.Shapes.Add(new RectangleShape
            {
                LayerId = layer.Id,
                LocalWidth = 1.0,
                LocalHeight = heightMm,
                Transform = Matrix2D.CreateTranslation(i * 2.0, 0.0)
            });
        }

        return doc.SerializeToJson();
    }
}
