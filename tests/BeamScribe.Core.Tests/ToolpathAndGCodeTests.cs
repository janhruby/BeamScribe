using System;
using System.Globalization;
using System.Linq;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;
using Xunit;

namespace BeamScribe.Core.Tests;

public class ToolpathAndGCodeTests
{
    [Fact]
    public void ToolpathGenerator_CutsInnerHoleBeforeOuterContour()
    {
        var doc = LaserDocument.CreateDefault();
        var cutLayer = doc.Layers[0];

        // Add outer BEFORE inner in document list to prove optimizer reorders inner first
        doc.Shapes.Add(new RectangleShape
        {
            Name = "Outer",
            LayerId = cutLayer.Id,
            LocalWidth = 50,
            LocalHeight = 50,
            Transform = Matrix2D.CreateTranslation(10, 10)
        });
        doc.Shapes.Add(new RectangleShape
        {
            Name = "InnerHole",
            LayerId = cutLayer.Id,
            LocalWidth = 10,
            LocalHeight = 10,
            Transform = Matrix2D.CreateTranslation(30, 30)
        });

        var machine = new MachineProfile { MaxSValue = 1000 };
        var job = new ToolpathGenerator().Generate(doc, machine, TestContext.Current.CancellationToken);

        var burnMoves = job.Moves.Where(m => !m.IsTravel).ToList();
        Assert.True(burnMoves.Count >= 8);

        // First 4 burn moves must belong to the inner 10x10 square (x in 30..40, y in 30..40)
        for (int i = 0; i < 4; i++)
        {
            Assert.InRange(burnMoves[i].Start.X, 29.9, 40.1);
            Assert.InRange(burnMoves[i].Start.Y, 29.9, 40.1);
        }
    }

    [Fact]
    public void GCodeEmitter_CurrentPositionMode_EmitsG91WithZeroNetDrift()
    {
        var doc = LaserDocument.CreateDefault();
        var cutLayer = doc.Layers[0];
        doc.Shapes.Add(new RectangleShape
        {
            LayerId = cutLayer.Id,
            LocalWidth = 30,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(100, 150)
        });

        var machine = new MachineProfile { LaserCommandMode = LaserCommandMode.M4Dynamic };
        var job = new ToolpathGenerator().Generate(doc, machine, TestContext.Current.CancellationToken);
        var gcode = GCodeEmitter.Emit(job, machine, OriginMode.CurrentPosition, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);

        Assert.Contains("G91", gcode);
        Assert.Contains("M4 S0", gcode);

        // Sum all G0/G1/modal X and Y deltas in G91 block; net displacement for a closed shape must be 0
        double sumX = 0, sumY = 0;
        bool inRel = false;
        string? firstMotionLine = null;
        foreach (var line in gcode)
        {
            if (line.StartsWith(';')) continue;
            if (line == "G91") { inRel = true; continue; }
            if (line == "G90") { inRel = false; continue; }
            if (!inRel) continue;
            if (!line.StartsWith("G0") && !line.StartsWith("G1") && !line.StartsWith('X') && !line.StartsWith('Y')) continue;

            firstMotionLine ??= line;
            foreach (var token in line.Split(' '))
            {
                if (token.StartsWith('X')) sumX += double.Parse(token[1..], CultureInfo.InvariantCulture);
                if (token.StartsWith('Y')) sumY += double.Parse(token[1..], CultureInfo.InvariantCulture);
            }
        }

        Assert.NotNull(firstMotionLine);
        Assert.DoesNotContain("X-100", firstMotionLine);
        Assert.DoesNotContain("Y-150", firstMotionLine);
        Assert.InRange(sumX, -0.002, 0.002);
        Assert.InRange(sumY, -0.002, 0.002);
    }

    [Fact]
    public void GCodeEmitter_CompactMode_UsesModalG1NoBareS0AndNoRedundantOriginRapid()
    {
        var doc = LaserDocument.CreateDefault();
        var cutLayer = doc.Layers[0];
        doc.Shapes.Add(new EllipseShape
        {
            LayerId = cutLayer.Id,
            LocalWidth = 30,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(20, 20)
        });
        doc.Shapes.Add(new RectangleShape
        {
            LayerId = cutLayer.Id,
            LocalWidth = 15,
            LocalHeight = 10,
            Transform = Matrix2D.CreateTranslation(70, 20)
        });

        var machine = new MachineProfile
        {
            UseCompactGCode = true,
            LaserCommandMode = LaserCommandMode.M4Dynamic
        };
        var job = new ToolpathGenerator().Generate(doc, machine, TestContext.Current.CancellationToken);
        var gcode = GCodeEmitter.Emit(job, machine, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);

        Assert.DoesNotContain(gcode, l => l.Trim() == "S0");
        Assert.DoesNotContain(gcode, l => !l.StartsWith(';') && l.Contains(';'));
        Assert.Contains(gcode, l => l.StartsWith('X'));

        int g90Index = gcode.IndexOf("G90");
        Assert.True(g90Index >= 0 && g90Index + 1 < gcode.Count);
        Assert.NotEqual("G0 X0 Y0", gcode[g90Index + 1]);

        int m5Index = gcode.LastIndexOf("M5");
        Assert.True(m5Index > 0);
        Assert.Equal("G1 S0", gcode[m5Index - 1]);
    }

    [Fact]
    public void GCodeEmitter_UserOriginMode_DoesNotRapidNegativeToOrigin()
    {
        var doc = LaserDocument.CreateDefault();
        var cutLayer = doc.Layers[0];
        doc.Shapes.Add(new RectangleShape
        {
            LayerId = cutLayer.Id,
            LocalWidth = 30,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(100, 150)
        });

        var machine = new MachineProfile();
        var job = new ToolpathGenerator().Generate(doc, machine, TestContext.Current.CancellationToken);
        var gcode = GCodeEmitter.Emit(job, machine, OriginMode.UserOrigin, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);

        var rapidLines = gcode.Where(l => l.StartsWith("G0 ")).ToList();
        Assert.NotEmpty(rapidLines);
        Assert.DoesNotContain(rapidLines, l => l.Contains("X-") || l.Contains("Y-"));
    }

    [Fact]
    public void GenerateFrameGCode_TracesExactBoundingBoxAtLowPower()
    {
        var bounds = new Rect2D(20, 30, 80, 40);
        var profile = new MachineProfile { MaxSValue = 1000, FramePowerPercent = 2.0, FrameSpeedMmPerMin = 3000 };
        var frame = GCodeEmitter.GenerateFrameGCode(bounds, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft);

        Assert.Contains("M3 S20", frame);
        Assert.Contains("G0 X20 Y30", frame);
        Assert.Contains("G1 X100 Y30 F3000", frame);
        Assert.Contains("G1 X100 Y70 F3000", frame);
        Assert.Contains("G1 X20 Y70 F3000", frame);
        Assert.Contains("G1 X20 Y30 F3000", frame);
        Assert.Equal("M5", frame[^1]);
    }

    [Fact]
    public void DashedPathGenerator_SplitsOpenLineIntoExactDashesAndGaps()
    {
        var line = new Polyline2D(new[] { new Point2D(0, 0), new Point2D(10, 0) }, isClosed: false);
        var dashes = DashedPathGenerator.SplitIntoDashes(line, dashLengthMm: 3.0, dashGapMm: 2.0);

        Assert.Equal(2, dashes.Count);
        Assert.False(dashes[0].IsClosed);
        Assert.Equal(0.0, dashes[0].Points[0].X, 4);
        Assert.Equal(3.0, dashes[0].Points[^1].X, 4);
        Assert.Equal(5.0, dashes[1].Points[0].X, 4);
        Assert.Equal(8.0, dashes[1].Points[^1].X, 4);
    }

    [Fact]
    public void DashedPathGenerator_PreservesCornersWhenDashSpansVertices()
    {
        var square = new Polyline2D(new[]
        {
            new Point2D(0, 0),
            new Point2D(10, 0),
            new Point2D(10, 10),
            new Point2D(0, 10)
        }, isClosed: true);

        var dashes = DashedPathGenerator.SplitIntoDashes(square, dashLengthMm: 12.0, dashGapMm: 3.0);

        Assert.True(dashes.Count >= 2);
        Assert.Equal(3, dashes[0].Points.Count);
        Assert.Equal(0.0, dashes[0].Points[0].X, 4);
        Assert.Equal(0.0, dashes[0].Points[0].Y, 4);
        Assert.Equal(10.0, dashes[0].Points[1].X, 4);
        Assert.Equal(0.0, dashes[0].Points[1].Y, 4);
        Assert.Equal(10.0, dashes[0].Points[2].X, 4);
        Assert.Equal(2.0, dashes[0].Points[2].Y, 4);

        Assert.Equal(10.0, dashes[1].Points[0].X, 4);
        Assert.Equal(5.0, dashes[1].Points[0].Y, 4);
    }

    [Fact]
    public void DashedPathGenerator_ZeroGapOrNonPositiveDash_HandlesSafely()
    {
        var line = new Polyline2D(new[] { new Point2D(0, 0), new Point2D(5, 0) }, isClosed: false);

        var solid = DashedPathGenerator.SplitIntoDashes(line, dashLengthMm: 3.0, dashGapMm: 0.0);
        Assert.Single(solid);
        Assert.Equal(5.0, solid[0].Length(), 4);

        var clamped = DashedPathGenerator.SplitIntoDashes(line, dashLengthMm: 0.0, dashGapMm: 1.0);
        Assert.NotEmpty(clamped);
        Assert.All(clamped, d => Assert.True(d.Length() <= DashedPathGenerator.MinDashLengthMm + 1e-4));
    }

    [Fact]
    public void ToolpathGenerator_DashedMode_EmitsAlternatingBurnAndTravelMovesAndGCode()
    {
        var doc = LaserDocument.CreateDefault();
        var layer = doc.Layers[0];
        layer.Mode = LaserOperationMode.Dashed;
        layer.DashLengthMm = 3.0;
        layer.DashGapMm = 2.0;
        layer.PowerPercent = 80.0;
        layer.Passes = 1;

        doc.Shapes.Add(new LineShape
        {
            LayerId = layer.Id,
            X1 = 0,
            Y1 = 0,
            X2 = 13,
            Y2 = 0
        });

        var machine = new MachineProfile { MaxSValue = 1000, UseCompactGCode = false };
        var job = new ToolpathGenerator().Generate(doc, machine, TestContext.Current.CancellationToken);

        var burnMoves = job.Moves.Where(m => !m.IsTravel).ToList();
        var travelMoves = job.Moves.Where(m => m.IsTravel).ToList();

        Assert.Equal(3, burnMoves.Count);
        Assert.Equal(9.0, job.TotalCutDistanceMm, 3);
        Assert.Equal(2, travelMoves.Count);
        Assert.All(travelMoves, m => Assert.Equal(0, m.PowerS));

        var gcode = GCodeEmitter.Emit(job, machine, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);
        Assert.Contains(gcode, l => l.StartsWith("G1 ") && l.Contains("S800"));
        Assert.Contains(gcode, l => l.StartsWith("G0 ") && l.Contains("S0"));
    }

    [Fact]
    public void ToolpathGenerator_DashedMode_MultiplePassesAlignExactSameDashes()
    {
        var doc = LaserDocument.CreateDefault();
        var layer = doc.Layers[0];
        layer.Mode = LaserOperationMode.Dashed;
        layer.DashLengthMm = 3.0;
        layer.DashGapMm = 2.0;
        layer.Passes = 2;

        doc.Shapes.Add(new LineShape { LayerId = layer.Id, X1 = 0, Y1 = 0, X2 = 11, Y2 = 0 });
        doc.Shapes.Add(new RectangleShape
        {
            LayerId = layer.Id,
            LocalWidth = 10,
            LocalHeight = 10,
            Transform = Matrix2D.CreateTranslation(20, 0)
        });

        var machine = new MachineProfile { MaxSValue = 1000 };
        var job = new ToolpathGenerator().Generate(doc, machine, TestContext.Current.CancellationToken);

        var burnMoves = job.Moves.Where(m => !m.IsTravel).ToList();
        Assert.True(burnMoves.Count >= 4 && burnMoves.Count % 2 == 0);

        int half = burnMoves.Count / 2;
        for (int i = 0; i < half; i++)
        {
            Assert.Equal(burnMoves[i].Start.X, burnMoves[i + half].Start.X, 4);
            Assert.Equal(burnMoves[i].Start.Y, burnMoves[i + half].Start.Y, 4);
            Assert.Equal(burnMoves[i].End.X, burnMoves[i + half].End.X, 4);
            Assert.Equal(burnMoves[i].End.Y, burnMoves[i + half].End.Y, 4);
        }
    }

    [Fact]
    public void ToolpathGenerator_DashedMode_AppliesKerfOffsetBeforeDashing()
    {
        var doc = LaserDocument.CreateDefault();
        var layer = doc.Layers[0];
        layer.Mode = LaserOperationMode.Dashed;
        layer.KerfOffsetMm = 0.25;
        layer.DashLengthMm = 4.0;
        layer.DashGapMm = 2.0;
        layer.Passes = 1;

        doc.Shapes.Add(new RectangleShape
        {
            LayerId = layer.Id,
            LocalWidth = 20,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(10, 10)
        });

        var machine = new MachineProfile { MaxSValue = 1000 };
        var job = new ToolpathGenerator().Generate(doc, machine, TestContext.Current.CancellationToken);

        Assert.Equal(20.5, job.Bounds.Width, 2);
        Assert.Equal(20.5, job.Bounds.Height, 2);
        Assert.True(job.TotalCutDistanceMm < 82.0);
    }

    [Fact]
    public void ToolpathGenerator_MultiPassFill_MatchesSequentialHatchGenerationAndEmitsWarnings()
    {
        var doc = LaserDocument.CreateDefault();
        var fillLayer = doc.Layers[0];
        fillLayer.Name = "FillLayer";
        fillLayer.Mode = LaserOperationMode.Fill;
        fillLayer.Passes = 3;
        fillLayer.SpeedMmPerMin = 2400;
        fillLayer.PowerPercent = 60;
        fillLayer.HatchIntervalMm = 1.0;
        fillLayer.HatchAngleDeg = 30;
        fillLayer.OverscanMm = 1.5;
        fillLayer.KerfOffsetMm = 0.1;

        var outer = new RectangleShape
        {
            LayerId = fillLayer.Id,
            LocalWidth = 20,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(10, 10)
        };
        var innerHole = new RectangleShape
        {
            LayerId = fillLayer.Id,
            LocalWidth = 8,
            LocalHeight = 8,
            Transform = Matrix2D.CreateTranslation(16, 16)
        };
        var openLine = new LineShape
        {
            LayerId = fillLayer.Id,
            X1 = 0,
            Y1 = 0,
            X2 = 5,
            Y2 = 5
        };

        doc.Shapes.Add(outer);
        doc.Shapes.Add(innerHole);
        doc.Shapes.Add(openLine);

        var machine = new MachineProfile { MaxSValue = 1000 };
        var job = new ToolpathGenerator().Generate(doc, machine, TestContext.Current.CancellationToken);

        Assert.Single(job.Warnings);
        Assert.Contains("skipped 1 open path(s)", job.Warnings[0], StringComparison.Ordinal);

        // Compare against sequential per-pass HatchFillGenerator.GenerateHatchMoves calls
        var closedPolys = outer.GetWorldPolylines(machine.CurveToleranceMm)
            .Concat(innerHole.GetWorldPolylines(machine.CurveToleranceMm))
            .ToList();
        var expectedMoves = new System.Collections.Generic.List<ToolpathMove>();
        var head = Point2D.Zero;
        for (int pass = 0; pass < fillLayer.Passes; pass++)
        {
            expectedMoves.AddRange(HatchFillGenerator.GenerateHatchMoves(closedPolys, fillLayer, machine, ref head, cancellationToken: TestContext.Current.CancellationToken));
        }

        Assert.Equal(expectedMoves.Count, job.Moves.Count);
        for (int i = 0; i < expectedMoves.Count; i++)
        {
            Assert.Equal(expectedMoves[i], job.Moves[i]);
        }
    }

    [Fact]
    public void ToolpathGenerator_MultiPassLine_ReplaysOptimizedOrderAndCutsHolesFirstEachPass()
    {
        var doc = LaserDocument.CreateDefault();
        var lineLayer = doc.Layers[0];
        lineLayer.Mode = LaserOperationMode.Line;
        lineLayer.Passes = 3;
        lineLayer.KerfOffsetMm = 0.15;

        doc.Shapes.Add(new RectangleShape
        {
            Name = "Outer",
            LayerId = lineLayer.Id,
            LocalWidth = 40,
            LocalHeight = 40,
            Transform = Matrix2D.CreateTranslation(10, 10)
        });
        doc.Shapes.Add(new RectangleShape
        {
            Name = "InnerHole",
            LayerId = lineLayer.Id,
            LocalWidth = 10,
            LocalHeight = 10,
            Transform = Matrix2D.CreateTranslation(25, 25)
        });
        doc.Shapes.Add(new LineShape
        {
            Name = "OpenCut",
            LayerId = lineLayer.Id,
            X1 = 70,
            Y1 = 10,
            X2 = 90,
            Y2 = 10
        });

        var machine = new MachineProfile { MaxSValue = 1000 };
        var multiPassJob = new ToolpathGenerator().Generate(doc, machine, TestContext.Current.CancellationToken);

        lineLayer.Passes = 1;
        var singlePassJob = new ToolpathGenerator().Generate(doc, machine, TestContext.Current.CancellationToken);

        var singleBurn = singlePassJob.Moves.Where(m => !m.IsTravel).ToList();
        var multiBurn = multiPassJob.Moves.Where(m => !m.IsTravel).ToList();

        Assert.NotEmpty(singleBurn);
        Assert.Equal(singleBurn.Count * 3, multiBurn.Count);

        for (int pass = 0; pass < 3; pass++)
        {
            int offset = pass * singleBurn.Count;
            for (int i = 0; i < singleBurn.Count; i++)
            {
                Assert.Equal(singleBurn[i], multiBurn[offset + i]);
            }
        }

        Assert.Empty(multiPassJob.Warnings);
    }

    [Fact]
    public void PathOptimizer_OptimizeLineOrder_OrdersOpenAndClosedDeterministicWithReversal()
    {
        var farLine = new Polyline2D(new[] { new Point2D(50, 0), new Point2D(40, 0) }, isClosed: false);
        var nearLineReversed = new Polyline2D(new[] { new Point2D(20, 0), new Point2D(5, 0) }, isClosed: false);
        var tieA = new Polyline2D(new[] { new Point2D(0, 100), new Point2D(10, 100) }, isClosed: false);
        var tieB = new Polyline2D(new[] { new Point2D(0, -100), new Point2D(10, -100) }, isClosed: false);

        var ordered = PathOptimizer.OptimizeLineOrder(Array.Empty<Polyline2D>(), new[] { farLine, nearLineReversed, tieA, tieB }, Point2D.Zero, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(4, ordered.Count);
        // nearLineReversed is closest at (5,0) so it must be picked first and reversed to (5,0)->(20,0)
        Assert.Equal(new Point2D(5, 0), ordered[0].Points[0]);
        Assert.Equal(new Point2D(20, 0), ordered[0].Points[^1]);
        // farLine is closest at (40,0) so it must be reversed to (40,0)->(50,0)
        Assert.Equal(new Point2D(40, 0), ordered[1].Points[0]);
        Assert.Equal(new Point2D(50, 0), ordered[1].Points[^1]);
        // tieA and tieB are equidistant from (50,0); original order tieA before tieB is preserved
        Assert.Equal(100, ordered[2].Points[0].Y, 4);
        Assert.Equal(-100, ordered[3].Points[0].Y, 4);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GCodeEmitter_AbsoluteCoords_ExactLineByLineOutput_CompactAndNonCompact(bool compact)
    {
        var layerId = Guid.NewGuid();
        var job = new ToolpathJob { Bounds = new Rect2D(10, 20, 30, 15) };
        job.Moves.Add(new ToolpathMove(new Point2D(0, 0), new Point2D(10.126, 20.004), IsTravel: true, IsOverscan: false, FeedRate: 3000, PowerS: 0, LayerId: layerId));
        job.Moves.Add(new ToolpathMove(new Point2D(10.126, 20.004), new Point2D(20.5, 20.004), IsTravel: false, IsOverscan: false, FeedRate: 1200.4, PowerS: 500, LayerId: layerId));
        // Within 0.5 feed delta -> no F word; same S -> no S word; modal G1 suppressed only in compact mode
        job.Moves.Add(new ToolpathMove(new Point2D(20.5, 20.004), new Point2D(20.503, 20.004), IsTravel: false, IsOverscan: false, FeedRate: 1200.8, PowerS: 500, LayerId: layerId));
        // Feed changes by > 0.5 and power changes
        job.Moves.Add(new ToolpathMove(new Point2D(20.503, 20.004), new Point2D(40, 35.125), IsTravel: false, IsOverscan: false, FeedRate: 1800, PowerS: 800, LayerId: layerId));
        // Travel resets S0 when _currentS != 0
        job.Moves.Add(new ToolpathMove(new Point2D(40, 35.125), new Point2D(15, 25), IsTravel: true, IsOverscan: false, FeedRate: 3000, PowerS: 0, LayerId: layerId));
        // Final burn leaves _currentS != 0 so EnsureLaserOffBeforeStop emits "G1 S0"
        job.Moves.Add(new ToolpathMove(new Point2D(15, 25), new Point2D(18, 25), IsTravel: false, IsOverscan: false, FeedRate: 1800, PowerS: 600, LayerId: layerId));

        var profile = new MachineProfile
        {
            Name = "Test\nLaser",
            WorkAreaWidthMm = 400,
            WorkAreaHeightMm = 300,
            UseCompactGCode = compact,
            LaserCommandMode = LaserCommandMode.M4Dynamic
        };

        var lines = GCodeEmitter.Emit(job, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);

        Assert.StartsWith("; Generated by BeamScribe (", lines[0], StringComparison.Ordinal);
        string[] actualBody = lines.Skip(1).ToArray();

        string[] expectedBody = compact
            ? new[]
            {
                "; Machine: Test Laser (400x300 mm)",
                "; Origin Mode: AbsoluteCoords",
                "G21",
                "M5",
                "M4 S0",
                "; Absolute positioning",
                "G90",
                "G0 X10.13 Y20",
                "G1 X20.5 Y20 F1200 S500",
                // (20.503, 20.004) formats to X20.5 Y20 in compact mode -> suppressed as duplicate
                "X40 Y35.13 F1800 S800",
                "G0 X15 Y25 S0",
                "G1 X18 Y25 S600",
                "M2",
                "G1 S0",
                "M5"
            }
            : new[]
            {
                "; Machine: Test Laser (400x300 mm)",
                "; Origin Mode: AbsoluteCoords",
                "G21",
                "M5",
                "M4 S0",
                "; Absolute positioning",
                "G90",
                "G0 X10.126 Y20.004",
                "G1 X20.5 Y20.004 F1200 S500",
                "G1 X20.503 Y20.004",
                "G1 X40 Y35.125 F1800 S800",
                "G0 X15 Y25 S0",
                "G1 X18 Y25 S600",
                "M2",
                "G1 S0",
                "M5"
            };

        Assert.Equal(expectedBody, actualBody);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GCodeEmitter_UserOrigin_ExactLineByLineOutput_CompactAndNonCompact(bool compact)
    {
        var layerId = Guid.NewGuid();
        var job = new ToolpathJob { Bounds = new Rect2D(100, 50, 20, 10) };
        job.Moves.Add(new ToolpathMove(new Point2D(100, 50), new Point2D(110.126, 55.254), IsTravel: false, IsOverscan: false, FeedRate: 1500, PowerS: 400, LayerId: layerId));
        job.Moves.Add(new ToolpathMove(new Point2D(110.126, 55.254), new Point2D(120, 60), IsTravel: false, IsOverscan: false, FeedRate: 1500, PowerS: 400, LayerId: layerId));

        var profile = new MachineProfile
        {
            Name = "Bench",
            WorkAreaWidthMm = 200,
            WorkAreaHeightMm = 200,
            UseCompactGCode = compact,
            LaserCommandMode = LaserCommandMode.M3Constant
        };

        var lines = GCodeEmitter.Emit(job, profile, OriginMode.UserOrigin, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);
        string[] actualBody = lines.Skip(1).ToArray();

        string[] expectedBody = compact
            ? new[]
            {
                "; Machine: Bench (200x200 mm)",
                "; Origin Mode: UserOrigin",
                "G21",
                "M5",
                "M3 S0",
                "; Absolute positioning",
                "G90",
                "G0 X0 Y0",
                "G1 X10.13 Y5.25 F1500 S400",
                "X20 Y10",
                "M2",
                "G1 S0",
                "M5"
            }
            : new[]
            {
                "; Machine: Bench (200x200 mm)",
                "; Origin Mode: UserOrigin",
                "G21",
                "M5",
                "M3 S0",
                "; Absolute positioning",
                "G90",
                "G0 X0 Y0",
                "G1 X10.126 Y5.254 F1500 S400",
                "G1 X20 Y10",
                "M2",
                "G1 S0",
                "M5"
            };

        Assert.Equal(expectedBody, actualBody);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GCodeEmitter_CurrentPosition_ExactLineByLineOutput_CompactAndNonCompact(bool compact)
    {
        var layerId = Guid.NewGuid();
        var job = new ToolpathJob { Bounds = new Rect2D(50, 50, 20, 10) };
        job.Moves.Add(new ToolpathMove(new Point2D(50, 50), new Point2D(60.126, 55.254), IsTravel: false, IsOverscan: false, FeedRate: 1200, PowerS: 300, LayerId: layerId));
        job.Moves.Add(new ToolpathMove(new Point2D(60.126, 55.254), new Point2D(70, 60), IsTravel: false, IsOverscan: false, FeedRate: 1200, PowerS: 300, LayerId: layerId));

        var profile = new MachineProfile
        {
            Name = "Bench",
            WorkAreaWidthMm = 200,
            WorkAreaHeightMm = 200,
            UseCompactGCode = compact,
            LaserCommandMode = LaserCommandMode.M4Dynamic
        };

        var lines = GCodeEmitter.Emit(job, profile, OriginMode.CurrentPosition, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);
        string[] actualBody = lines.Skip(1).ToArray();

        string[] expectedBody = compact
            ? new[]
            {
                "; Machine: Bench (200x200 mm)",
                "; Origin Mode: CurrentPosition",
                "G21",
                "M5",
                "M4 S0",
                "; Relative positioning from current laser head",
                "G91",
                "G1 X10.13 Y5.25 F1200 S300",
                "X9.87 Y4.75",
                "M2",
                "G90",
                "G1 S0",
                "M5"
            }
            : new[]
            {
                "; Machine: Bench (200x200 mm)",
                "; Origin Mode: CurrentPosition",
                "G21",
                "M5",
                "M4 S0",
                "; Relative positioning from current laser head",
                "G91",
                "G1 X10.126 Y5.254 F1200 S300",
                "G1 X9.874 Y4.746",
                "M2",
                "G90",
                "G1 S0",
                "M5"
            };

        Assert.Equal(expectedBody, actualBody);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GCodeEmitter_NegativeZeroClampingAndInvariantCulture_FormatsIdenticallyUnderCommaLocale(bool compact)
    {
        var layerId = Guid.NewGuid();
        // Values just below and above the clamping thresholds (0.005 compact, 0.0005 non-compact)
        var job = new ToolpathJob { Bounds = new Rect2D(-1, -1, 12, 12) };
        job.Moves.Add(new ToolpathMove(new Point2D(0, 0), new Point2D(-0.0049, -0.00049), IsTravel: true, IsOverscan: false, FeedRate: 1000, PowerS: 0, LayerId: layerId));
        job.Moves.Add(new ToolpathMove(new Point2D(-0.0049, -0.00049), new Point2D(-0.0, 10.5), IsTravel: false, IsOverscan: false, FeedRate: 1500.6, PowerS: 750, LayerId: layerId));

        var profile = new MachineProfile
        {
            Name = "CommaTest",
            WorkAreaWidthMm = 300.5,
            WorkAreaHeightMm = 200.5,
            UseCompactGCode = compact,
            LaserCommandMode = LaserCommandMode.M4Dynamic
        };

        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("cs-CZ");
            var lines = GCodeEmitter.Emit(job, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);

            // Motion lines must use invariant '.' decimals and never emit X-0 or Y-0
            var motionLines = lines.Where(l => l.StartsWith("G0 ", StringComparison.Ordinal) || l.StartsWith("G1 ", StringComparison.Ordinal) || l.StartsWith('X')).ToList();
            Assert.DoesNotContain(motionLines, l => l.Split(' ').Any(t => t == "X-0" || t == "Y-0"));
            Assert.DoesNotContain(motionLines, l => l.Contains(',', StringComparison.Ordinal));

            if (compact)
            {
                Assert.Equal(new[] { "G0 X0 Y0", "G1 X0 Y10.5 F1501 S750", "G1 S0" }, motionLines);
            }
            else
            {
                Assert.Equal(new[] { "G0 X-0.005 Y0", "G1 X0 Y10.5 F1501 S750", "G1 S0" }, motionLines);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void GCodeEmitter_EmptyJob_EmitsMinimalHeaderAndFooter()
    {
        var job = new ToolpathJob();
        var profile = new MachineProfile { Name = "EmptyTest", WorkAreaWidthMm = 300, WorkAreaHeightMm = 200 };

        var lines = GCodeEmitter.Emit(job, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);

        Assert.Equal(6, lines.Count);
        Assert.StartsWith("; Generated by BeamScribe (", lines[0], StringComparison.Ordinal);
        Assert.Equal(
            new[]
            {
                "; Machine: EmptyTest (300x200 mm)",
                "; Origin Mode: AbsoluteCoords",
                "G21",
                "M5",
                "M2"
            },
            lines.Skip(1).ToArray());
    }

    [Fact]
    public void GCodeEmitter_ExtremeNumericValues_UsesStringBuilderFallbackWithoutTruncation()
    {
        var layerId = Guid.NewGuid();
        const double huge = 1e200;
        var job = new ToolpathJob { Bounds = new Rect2D(0, 0, 10, 10) };
        job.Moves.Add(new ToolpathMove(new Point2D(0, 0), new Point2D(huge, -huge), IsTravel: true, IsOverscan: false, FeedRate: huge, PowerS: 0, LayerId: layerId));
        job.Moves.Add(new ToolpathMove(new Point2D(huge, -huge), new Point2D(huge * 2, -huge * 2), IsTravel: false, IsOverscan: false, FeedRate: huge, PowerS: 900, LayerId: layerId));

        var profile = new MachineProfile
        {
            Name = "Extreme",
            UseCompactGCode = false
        };

        var absLines = GCodeEmitter.Emit(job, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);
        string expectedHuge = huge.ToString("0.###", CultureInfo.InvariantCulture);
        string expectedHuge2 = (huge * 2).ToString("0.###", CultureInfo.InvariantCulture);
        string expectedFeed = Math.Round(ToolpathLimits.ClampSpeedMmPerMin(huge), 0).ToString(CultureInfo.InvariantCulture);

        Assert.Contains($"G0 X{expectedHuge} Y-{expectedHuge}", absLines);
        Assert.Contains($"G1 X{expectedHuge2} Y-{expectedHuge2} F{expectedFeed} S900", absLines);

        var relLines = GCodeEmitter.Emit(job, profile, OriginMode.CurrentPosition, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);
        Assert.Contains($"G0 X{expectedHuge} Y-{expectedHuge}", relLines);
        Assert.Contains($"G1 X{expectedHuge} Y-{expectedHuge} F{expectedFeed} S900", relLines);
    }

    [Fact]
    public void GenerateFrameGCode_ExactLineByLineOutput_AcrossOriginModes()
    {
        var bounds = new Rect2D(20, 30, 80, 40);
        var profile = new MachineProfile { MaxSValue = 1000, FramePowerPercent = 2.0, FrameSpeedMmPerMin = 3000 };

        var absFrame = GCodeEmitter.GenerateFrameGCode(bounds, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft);
        Assert.Equal(
            new[]
            {
                "G21",
                "M5",
                "G90",
                "G0 X20 Y30",
                "M3 S20",
                "G1 X100 Y30 F3000",
                "G1 X100 Y70 F3000",
                "G1 X20 Y70 F3000",
                "G1 X20 Y30 F3000",
                "M5"
            },
            absFrame);

        var userFrame = GCodeEmitter.GenerateFrameGCode(bounds, profile, OriginMode.UserOrigin, AnchorPoint.BottomLeft);
        Assert.Equal(
            new[]
            {
                "G21",
                "M5",
                "G90",
                "G0 X0 Y0",
                "M3 S20",
                "G1 X80 Y0 F3000",
                "G1 X80 Y40 F3000",
                "G1 X0 Y40 F3000",
                "G1 X0 Y0 F3000",
                "M5"
            },
            userFrame);

        var relFrame = GCodeEmitter.GenerateFrameGCode(bounds, profile, OriginMode.CurrentPosition, AnchorPoint.Center);
        Assert.Equal(
            new[]
            {
                "G21",
                "M5",
                "G91",
                "G0 X-40 Y-20",
                "M3 S20",
                "G1 X80 Y0 F3000",
                "G1 X0 Y40 F3000",
                "G1 X-80 Y0 F3000",
                "G1 X0 Y-40 F3000",
                "M5",
                "G0 X40 Y20",
                "G90"
            },
            relFrame);

        var relBottomLeftFrame = GCodeEmitter.GenerateFrameGCode(bounds, profile, OriginMode.CurrentPosition, AnchorPoint.BottomLeft);
        Assert.Equal(
            new[]
            {
                "G21",
                "M5",
                "G91",
                "M3 S20",
                "G1 X80 Y0 F3000",
                "G1 X0 Y40 F3000",
                "G1 X-80 Y0 F3000",
                "G1 X0 Y-40 F3000",
                "M5",
                "G90"
            },
            relBottomLeftFrame);
    }

    [Fact]
    public void ToolpathGenerator_NestedTransformedGroups_MatchesBakedLeafToolpathAndGCode()
    {
        var groupedDoc = LaserDocument.CreateDefault();
        var lineLayer = groupedDoc.Layers[0];
        lineLayer.Mode = LaserOperationMode.Line;
        lineLayer.KerfOffsetMm = 0.1;
        lineLayer.Passes = 1;

        var fillLayer = new LaserLayer
        {
            Name = "Fill",
            Order = 1,
            Mode = LaserOperationMode.Fill,
            HatchIntervalMm = 1.5,
            HatchAngleDeg = 15,
            OverscanMm = 0.5,
            PowerPercent = 50,
            SpeedMmPerMin = 2000
        };
        groupedDoc.Layers.Add(fillLayer);

        var closedPath = new PathShape
        {
            Name = "ClosedPath",
            LayerId = lineLayer.Id,
            Transform = Matrix2D.Multiply(Matrix2D.CreateTranslation(5, 3), Matrix2D.CreateRotationDegrees(15)),
            SubPaths = new List<Polyline2D>
            {
                new(new[]
                {
                    new Point2D(0, 0),
                    new Point2D(18, 0),
                    new Point2D(14, 12),
                    new Point2D(2, 10)
                }, isClosed: true)
            }
        };

        var openPath = new PathShape
        {
            Name = "OpenPath",
            LayerId = lineLayer.Id,
            Transform = Matrix2D.CreateTranslation(22, 4),
            SubPaths = new List<Polyline2D>
            {
                new(new[]
                {
                    new Point2D(15, 0),
                    new Point2D(8, 5),
                    new Point2D(0, 2)
                }, isClosed: false)
            }
        };

        var ellipse = new EllipseShape
        {
            Name = "Ellipse",
            LayerId = fillLayer.Id,
            LocalWidth = 14,
            LocalHeight = 10,
            Transform = Matrix2D.Multiply(Matrix2D.CreateTranslation(10, 18), Matrix2D.CreateScale(1.1, 0.9))
        };

        var text = new TextShape
        {
            Name = "Label",
            LayerId = lineLayer.Id,
            Text = "BEAM",
            FontFamily = "Arial",
            FontSizeMm = 14,
            Transform = Matrix2D.CreateTranslation(3, 28)
        };

        var hiddenLeaf = new RectangleShape
        {
            Name = "HiddenLeaf",
            LayerId = lineLayer.Id,
            LocalWidth = 50,
            LocalHeight = 50,
            IsVisible = false
        };

        var innerGroup = new GroupShape
        {
            Name = "InnerGroup",
            Transform = Matrix2D.Multiply(Matrix2D.CreateTranslation(12, -8), Matrix2D.CreateScale(1.25, 0.85)),
            Children = new List<ShapeItem> { closedPath, openPath, ellipse, text, hiddenLeaf }
        };

        var hiddenSubGroup = new GroupShape
        {
            Name = "HiddenSubGroup",
            IsVisible = false,
            Children = new List<ShapeItem>
            {
                new RectangleShape
                {
                    Name = "InsideHiddenGroup",
                    LayerId = lineLayer.Id,
                    LocalWidth = 40,
                    LocalHeight = 40
                }
            }
        };

        var outerGroup = new GroupShape
        {
            Name = "OuterGroup",
            Transform = Matrix2D.Multiply(Matrix2D.CreateTranslation(45, 30), Matrix2D.CreateRotationDegrees(25)),
            Children = new List<ShapeItem> { innerGroup, hiddenSubGroup }
        };

        groupedDoc.Shapes.Add(outerGroup);

        // Build equivalent flat document using legacy baked EnumerateLeafShapes()
        var bakedDoc = new LaserDocument
        {
            OriginMode = groupedDoc.OriginMode,
            Layers = new List<LaserLayer>(groupedDoc.Layers)
        };
        foreach (var shape in groupedDoc.Shapes)
        {
            if (!shape.IsVisible) continue;
            foreach (var leaf in shape.EnumerateLeafShapes())
            {
                if (!leaf.IsVisible) continue;
                bakedDoc.Shapes.Add(leaf);
            }
        }

        var profile = new MachineProfile
        {
            CurveToleranceMm = 0.05,
            MaxSValue = 1000,
            WorkAreaWidthMm = 400,
            WorkAreaHeightMm = 300
        };

        var generator = new ToolpathGenerator();
        var groupedJob = generator.Generate(groupedDoc, profile, TestContext.Current.CancellationToken);
        var bakedJob = generator.Generate(bakedDoc, profile, TestContext.Current.CancellationToken);

        Assert.NotEmpty(groupedJob.Moves);
        Assert.Equal(bakedJob.Moves.Count, groupedJob.Moves.Count);

        for (int i = 0; i < bakedJob.Moves.Count; i++)
        {
            var expected = bakedJob.Moves[i];
            var actual = groupedJob.Moves[i];
            Assert.Equal(expected.IsTravel, actual.IsTravel);
            Assert.Equal(expected.IsOverscan, actual.IsOverscan);
            Assert.Equal(expected.FeedRate, actual.FeedRate, 9);
            Assert.Equal(expected.PowerS, actual.PowerS);
            Assert.Equal(expected.LayerId, actual.LayerId);
            Assert.Equal(expected.Start.X, actual.Start.X, 9);
            Assert.Equal(expected.Start.Y, actual.Start.Y, 9);
            Assert.Equal(expected.End.X, actual.End.X, 9);
            Assert.Equal(expected.End.Y, actual.End.Y, 9);
        }

        Assert.Equal(bakedJob.Bounds.MinX, groupedJob.Bounds.MinX, 9);
        Assert.Equal(bakedJob.Bounds.MinY, groupedJob.Bounds.MinY, 9);
        Assert.Equal(bakedJob.Bounds.MaxX, groupedJob.Bounds.MaxX, 9);
        Assert.Equal(bakedJob.Bounds.MaxY, groupedJob.Bounds.MaxY, 9);
        Assert.Equal(bakedJob.TotalCutDistanceMm, groupedJob.TotalCutDistanceMm, 9);
        Assert.Equal(bakedJob.TotalTravelDistanceMm, groupedJob.TotalTravelDistanceMm, 9);
        Assert.Equal(bakedJob.Warnings, groupedJob.Warnings);

        var groupedGCode = GCodeEmitter.Emit(groupedJob, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);
        var bakedGCode = GCodeEmitter.Emit(bakedJob, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);
        Assert.Equal(bakedGCode.Skip(1), groupedGCode.Skip(1));
    }

    [Fact]
    public void ToolpathGenerator_RepeatedGenerateOnGroupedDocument_ReusesTextShapeLocalOutlines()
    {
        var doc = LaserDocument.CreateDefault();
        var layer = doc.Layers[0];

        var text = new TextShape
        {
            Name = "GroupedText",
            LayerId = layer.Id,
            Text = "LASER",
            FontFamily = "Arial",
            FontSizeMm = 18,
            Transform = Matrix2D.CreateTranslation(5, 5)
        };

        var innerGroup = new GroupShape
        {
            Transform = Matrix2D.CreateRotationDegrees(15),
            Children = new List<ShapeItem> { text }
        };

        var outerGroup = new GroupShape
        {
            Transform = Matrix2D.CreateTranslation(30, 20),
            Children = new List<ShapeItem> { innerGroup }
        };

        doc.Shapes.Add(outerGroup);

        var profile = new MachineProfile { CurveToleranceMm = 0.05 };
        var generator = new ToolpathGenerator();

        var firstJob = generator.Generate(doc, profile, TestContext.Current.CancellationToken);
        Assert.NotEmpty(firstJob.Moves);
        Assert.Equal(1, text.LocalOutlineBuildCount);

        var secondJob = generator.Generate(doc, profile, TestContext.Current.CancellationToken);
        var thirdJob = generator.Generate(doc, profile, TestContext.Current.CancellationToken);

        Assert.Equal(1, text.LocalOutlineBuildCount);
        Assert.Equal(firstJob.Moves.Count, secondJob.Moves.Count);
        Assert.Equal(firstJob.Moves.Count, thirdJob.Moves.Count);
    }

    [Fact]
    public void ToolpathGenerator_CachedWorldPolylines_AreNotMutatedByDownstreamStages()
    {
        var doc = LaserDocument.CreateDefault();
        var layer = doc.Layers[0];

        // Open polyline oriented so its end is closer to origin (0,0), triggering reversal in PathOptimizer
        var openPath = new PathShape
        {
            Name = "ReversibleOpenPath",
            LayerId = layer.Id,
            Transform = Matrix2D.CreateTranslation(5, 5),
            SubPaths = new List<Polyline2D>
            {
                new(new[]
                {
                    new Point2D(40, 20),
                    new Point2D(20, 10),
                    new Point2D(1, 1)
                }, isClosed: false)
            }
        };

        var closedPath = new PathShape
        {
            Name = "ClosedBox",
            LayerId = layer.Id,
            Transform = Matrix2D.CreateTranslation(50, 10),
            SubPaths = new List<Polyline2D>
            {
                new(new[]
                {
                    new Point2D(0, 0),
                    new Point2D(20, 0),
                    new Point2D(20, 15),
                    new Point2D(0, 15)
                }, isClosed: true)
            }
        };

        var group = new GroupShape
        {
            Transform = Matrix2D.CreateTranslation(10, 10),
            Children = new List<ShapeItem> { openPath, closedPath }
        };
        doc.Shapes.Add(group);

        var profile = new MachineProfile { CurveToleranceMm = 0.05 };
        double tol = MachineProfileLimits.ClampCurveToleranceMm(profile.CurveToleranceMm);

        // Warm caches and snapshot exact cached polyline geometry before toolpath generation
        var snapshots = new List<(ShapeItem Leaf, Matrix2D Transform, List<(bool IsClosed, Point2D[] Points)> Expected)>();
        foreach (var (leaf, worldTransform) in group.EnumerateLeafShapesWithTransform())
        {
            var cached = leaf.GetCachedWorldPolylines(worldTransform, tol);
            var expected = cached
                .Select(p => (p.IsClosed, p.Points.ToArray()))
                .ToList();
            snapshots.Add((leaf, worldTransform, expected));
        }

        var generator = new ToolpathGenerator();
        var modes = new[]
        {
            (Mode: LaserOperationMode.Line, Kerf: 0.2),
            (Mode: LaserOperationMode.Dashed, Kerf: 0.15),
            (Mode: LaserOperationMode.Fill, Kerf: 0.1)
        };

        foreach (var (mode, kerf) in modes)
        {
            layer.Mode = mode;
            layer.KerfOffsetMm = kerf;
            layer.DashLengthMm = 3.0;
            layer.DashGapMm = 2.0;
            layer.HatchIntervalMm = 2.0;
            layer.Passes = 2;

            var job = generator.Generate(doc, profile, TestContext.Current.CancellationToken);
            Assert.NotEmpty(job.Moves);

            foreach (var (leaf, worldTransform, expected) in snapshots)
            {
                var actual = leaf.GetCachedWorldPolylines(worldTransform, tol);
                Assert.Equal(expected.Count, actual.Count);
                for (int p = 0; p < expected.Count; p++)
                {
                    Assert.Equal(expected[p].IsClosed, actual[p].IsClosed);
                    Assert.Equal(expected[p].Points, actual[p].Points);
                }
            }
        }
    }

    [Fact]
    public void GCodeEmitter_CustomStartAndEndGCode_EmittedInExpectedOrder_AbsoluteAndCurrentPosition()
    {
        var layerId = Guid.NewGuid();
        var job = new ToolpathJob { Bounds = new Rect2D(10, 10, 20, 10) };
        job.Moves.Add(new ToolpathMove(new Point2D(10, 10), new Point2D(30, 20), IsTravel: false, IsOverscan: false, FeedRate: 1200, PowerS: 500, LayerId: layerId));

        var profile = new MachineProfile
        {
            Name = "Custom",
            WorkAreaWidthMm = 400,
            WorkAreaHeightMm = 400,
            UseCompactGCode = true,
            LaserCommandMode = LaserCommandMode.M4Dynamic,
            JobStartGCode = "; air assist on\r\nM8\r\n\r\nG21\0\x07\nM5",
            JobEndGCode = "M9\r\n\r\n; park head\r\nM2"
        };

        var absLines = GCodeEmitter.Emit(job, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);
        Assert.Equal(
            new[]
            {
                "; Machine: Custom (400x400 mm)",
                "; Origin Mode: AbsoluteCoords",
                "; air assist on",
                "M8",
                "G21",
                "M5",
                "M4 S0",
                "; Absolute positioning",
                "G90",
                "G0 X10 Y10",
                "G1 X30 Y20 F1200 S500",
                "M9",
                "; park head",
                "M2",
                "G1 S0",
                "M5"
            },
            absLines.Skip(1).ToArray());

        var relLines = GCodeEmitter.Emit(job, profile, OriginMode.CurrentPosition, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);
        Assert.Equal(
            new[]
            {
                "; Machine: Custom (400x400 mm)",
                "; Origin Mode: CurrentPosition",
                "; air assist on",
                "M8",
                "G21",
                "M5",
                "M4 S0",
                "; Relative positioning from current laser head",
                "G91",
                "G1 X20 Y10 F1200 S500",
                "M9",
                "; park head",
                "M2",
                "G90",
                "G1 S0",
                "M5"
            },
            relLines.Skip(1).ToArray());

        Assert.DoesNotContain(absLines, l => l.Contains('\r') || l.Contains('\n') || l.Contains('\0'));
        Assert.DoesNotContain(relLines, l => l.Contains('\r') || l.Contains('\n') || l.Contains('\0'));
    }

    [Fact]
    public void GCodeEmitter_EmptyCustomStartAndEndGCode_OmitsDefaultsWhileKeepingSafetyShutoff()
    {
        var layerId = Guid.NewGuid();
        var job = new ToolpathJob { Bounds = new Rect2D(0, 0, 10, 10) };
        job.Moves.Add(new ToolpathMove(new Point2D(0, 0), new Point2D(10, 10), IsTravel: false, IsOverscan: false, FeedRate: 1000, PowerS: 300, LayerId: layerId));

        var profile = new MachineProfile
        {
            Name = "Bare",
            WorkAreaWidthMm = 200,
            WorkAreaHeightMm = 200,
            UseCompactGCode = true,
            LaserCommandMode = LaserCommandMode.M4Dynamic,
            JobStartGCode = "",
            JobEndGCode = "   \r\n  "
        };

        var lines = GCodeEmitter.Emit(job, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);
        Assert.Equal(
            new[]
            {
                "; Machine: Bare (200x200 mm)",
                "; Origin Mode: AbsoluteCoords",
                "G21",
                "M5",
                "M4 S0",
                "; Absolute positioning",
                "G90",
                "G0 X0 Y0",
                "G1 X10 Y10 F1000 S300",
                "G1 S0",
                "M5"
            },
            lines.Skip(1).ToArray());
    }

    [Fact]
    public void GenerateFrameGCode_IgnoresCustomJobStartAndEndGCode()
    {
        var bounds = new Rect2D(20, 30, 80, 40);
        var profile = new MachineProfile
        {
            MaxSValue = 1000,
            FramePowerPercent = 2.0,
            FrameSpeedMmPerMin = 3000,
            JobStartGCode = "M8\nG4 P1",
            JobEndGCode = "M9\nM2"
        };

        var frame = GCodeEmitter.GenerateFrameGCode(bounds, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft);
        Assert.DoesNotContain("M8", frame);
        Assert.DoesNotContain("G4 P1", frame);
        Assert.DoesNotContain("M9", frame);
        Assert.DoesNotContain("M2", frame);
        Assert.Equal("G21", frame[0]);
        Assert.Equal("M5", frame[^1]);
    }

    [Fact]
    public void GCodeEmitter_AirAssistTransitions_EmitMinimalM7M8M9AndAutoOffAtEnd()
    {
        var offLayer = Guid.NewGuid();
        var m8Layer = Guid.NewGuid();
        var m7Layer = Guid.NewGuid();
        var bothLayer = Guid.NewGuid();

        var job = new ToolpathJob { Bounds = new Rect2D(0, 0, 40, 10) };
        job.LayerAirAssistModes[offLayer] = AirAssistMode.Off;
        job.LayerAirAssistModes[m8Layer] = AirAssistMode.M8Flood;
        job.LayerAirAssistModes[m7Layer] = AirAssistMode.M7Mist;
        job.LayerAirAssistModes[bothLayer] = AirAssistMode.M7AndM8;

        job.Moves.Add(new ToolpathMove(new Point2D(0, 0), new Point2D(10, 0), false, false, 1000, 300, offLayer));
        job.Moves.Add(new ToolpathMove(new Point2D(10, 0), new Point2D(20, 0), false, false, 1000, 500, m8Layer));
        job.Moves.Add(new ToolpathMove(new Point2D(20, 0), new Point2D(30, 0), false, false, 1000, 400, m7Layer));
        job.Moves.Add(new ToolpathMove(new Point2D(30, 0), new Point2D(40, 0), false, false, 1000, 600, bothLayer));

        var profile = new MachineProfile
        {
            Name = "AirAssist",
            WorkAreaWidthMm = 400,
            WorkAreaHeightMm = 400,
            UseCompactGCode = true,
            LaserCommandMode = LaserCommandMode.M4Dynamic
        };

        var lines = GCodeEmitter.Emit(job, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);
        var coolantLines = lines.Where(l => l is "M7" or "M8" or "M9").ToArray();
        Assert.Equal(new[] { "M8", "M9", "M7", "M8", "M9" }, coolantLines);

        // Final auto M9 must appear after JobEndGCode (M2) and before G1 S0 / M5
        int m2Idx = lines.LastIndexOf("M2");
        int lastM9Idx = lines.LastIndexOf("M9");
        int g1S0Idx = lines.LastIndexOf("G1 S0");
        int m5Idx = lines.LastIndexOf("M5");
        Assert.True(m2Idx < lastM9Idx && lastM9Idx < g1S0Idx && g1S0Idx < m5Idx);

        // Default Off layers emit zero M7/M8/M9 lines
        var offJob = new ToolpathJob { Bounds = new Rect2D(0, 0, 10, 0) };
        offJob.LayerAirAssistModes[offLayer] = AirAssistMode.Off;
        offJob.Moves.Add(new ToolpathMove(new Point2D(0, 0), new Point2D(10, 0), false, false, 1000, 300, offLayer));
        var offLines = GCodeEmitter.Emit(offJob, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(offLines, l => l is "M7" or "M8" or "M9");
    }

    [Fact]
    public void GCodeEmitter_PostJobOrder_EmitsCustomEndThenM9ThenG90ThenG1S0ThenM5()
    {
        var airLayer = Guid.NewGuid();
        var job = new ToolpathJob { Bounds = new Rect2D(0, 0, 20, 10) };
        job.LayerAirAssistModes[airLayer] = AirAssistMode.M8Flood;
        job.Moves.Add(new ToolpathMove(new Point2D(0, 0), new Point2D(20, 10), false, false, 1200, 500, airLayer));

        var profile = new MachineProfile
        {
            Name = "PostOrder",
            WorkAreaWidthMm = 400,
            WorkAreaHeightMm = 400,
            UseCompactGCode = true,
            LaserCommandMode = LaserCommandMode.M4Dynamic,
            JobEndGCode = "; custom end\nG4 P5\nM2"
        };

        var lines = GCodeEmitter.Emit(job, profile, OriginMode.CurrentPosition, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);
        Assert.Equal(
            new[]
            {
                "; Machine: PostOrder (400x400 mm)",
                "; Origin Mode: CurrentPosition",
                "G21",
                "M5",
                "M4 S0",
                "; Relative positioning from current laser head",
                "G91",
                "M8",
                "G1 X20 Y10 F1200 S500",
                "; custom end",
                "G4 P5",
                "M2",
                "M9",
                "G90",
                "G1 S0",
                "M5"
            },
            lines.Skip(1).ToArray());
    }
}
