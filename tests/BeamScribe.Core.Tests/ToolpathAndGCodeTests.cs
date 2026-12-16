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

        Assert.Contains("G91 ; Relative positioning from current laser head", gcode);
        Assert.Contains("M4 S0", gcode);

        // Sum all G0/G1 X and Y deltas in G91 block; net displacement with ReturnToOriginOnFinish must be 0
        double sumX = 0, sumY = 0;
        bool inRel = false;
        foreach (var line in gcode)
        {
            if (line.StartsWith("G91")) { inRel = true; continue; }
            if (line.StartsWith("G90")) { inRel = false; continue; }
            if (!inRel) continue;
            if (!line.StartsWith("G0") && !line.StartsWith("G1")) continue;

            foreach (var token in line.Split(' '))
            {
                if (token.StartsWith('X')) sumX += double.Parse(token[1..], CultureInfo.InvariantCulture);
                if (token.StartsWith('Y')) sumY += double.Parse(token[1..], CultureInfo.InvariantCulture);
            }
        }

        Assert.InRange(sumX, -0.002, 0.002);
        Assert.InRange(sumY, -0.002, 0.002);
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
}
