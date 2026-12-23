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
        var job = new ToolpathGenerator().Generate(doc, machine);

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

        var machine = new MachineProfile { ReturnToOriginOnFinish = true, LaserCommandMode = LaserCommandMode.M4Dynamic };
        var job = new ToolpathGenerator().Generate(doc, machine);
        var gcode = GCodeEmitter.Emit(job, machine, OriginMode.CurrentPosition, AnchorPoint.BottomLeft);

        Assert.Contains("G91", gcode);
        Assert.Contains("M4 S0", gcode);

        // Sum all G0/G1/modal X and Y deltas in G91 block; net displacement with ReturnToOriginOnFinish must be 0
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
            ReturnToOriginOnFinish = true,
            LaserCommandMode = LaserCommandMode.M4Dynamic
        };
        var job = new ToolpathGenerator().Generate(doc, machine);
        var gcode = GCodeEmitter.Emit(job, machine, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft);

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

        var machine = new MachineProfile { ReturnToOriginOnFinish = true };
        var job = new ToolpathGenerator().Generate(doc, machine);
        var gcode = GCodeEmitter.Emit(job, machine, OriginMode.UserOrigin, AnchorPoint.BottomLeft);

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
        var job = new ToolpathGenerator().Generate(doc, machine);

        var burnMoves = job.Moves.Where(m => !m.IsTravel).ToList();
        var travelMoves = job.Moves.Where(m => m.IsTravel).ToList();

        Assert.Equal(3, burnMoves.Count);
        Assert.Equal(9.0, job.TotalCutDistanceMm, 3);
        Assert.Equal(2, travelMoves.Count);
        Assert.All(travelMoves, m => Assert.Equal(0, m.PowerS));

        var gcode = GCodeEmitter.Emit(job, machine, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft);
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
        var job = new ToolpathGenerator().Generate(doc, machine);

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
        var job = new ToolpathGenerator().Generate(doc, machine);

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
        var job = new ToolpathGenerator().Generate(doc, machine);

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
            expectedMoves.AddRange(HatchFillGenerator.GenerateHatchMoves(closedPolys, fillLayer, machine, ref head));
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
        var multiPassJob = new ToolpathGenerator().Generate(doc, machine);

        lineLayer.Passes = 1;
        var singlePassJob = new ToolpathGenerator().Generate(doc, machine);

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

        var ordered = PathOptimizer.OptimizeLineOrder(
            Array.Empty<Polyline2D>(),
            new[] { farLine, nearLineReversed, tieA, tieB },
            Point2D.Zero);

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
}
