using System.Collections.Generic;
using System.Linq;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;
using Xunit;

namespace BeamScribe.Core.Tests;

public class HatchFillAndKerfTests
{
    [Fact]
    public void KerfOffset_ExpandsSquareOutwardByExactAmount()
    {
        var square = new Polyline2D(new[]
        {
            new Point2D(10, 10),
            new Point2D(30, 10),
            new Point2D(30, 30),
            new Point2D(10, 30)
        }, isClosed: true);

        var paths = Clipper2Helper.NormalizeClosedPolygons(new[] { square });
        var expanded = Clipper2Helper.ApplyKerfOffset(paths, kerfMm: 0.25);
        var outPolys = Clipper2Helper.ToPolylines2D(expanded, isClosed: true);

        Assert.Single(outPolys);
        var b = outPolys[0].GetBounds();
        Assert.Equal(20.5, b.Width, 2);
        Assert.Equal(20.5, b.Height, 2);
        Assert.Equal(9.75, b.MinX, 2);
        Assert.Equal(9.75, b.MinY, 2);
    }

    [Fact]
    public void KerfOffset_DirectCallerWithUnnormalizedOverlappingSquares_UnionsAndInflates()
    {
        var left = new Polyline2D(new[]
        {
            new Point2D(10, 10),
            new Point2D(25, 10),
            new Point2D(25, 30),
            new Point2D(10, 30)
        }, isClosed: true);
        var right = new Polyline2D(new[]
        {
            new Point2D(20, 10),
            new Point2D(35, 10),
            new Point2D(35, 30),
            new Point2D(20, 30)
        }, isClosed: true);

        var rawPaths = Clipper2Helper.ToPaths64(new[] { left, right });
        var expanded = Clipper2Helper.ApplyKerfOffset(rawPaths, kerfMm: 0.25);
        var outPolys = Clipper2Helper.ToPolylines2D(expanded, isClosed: true);

        Assert.Single(outPolys);
        var b = outPolys[0].GetBounds();
        Assert.Equal(25.5, b.Width, 2);
        Assert.Equal(20.5, b.Height, 2);
        Assert.Equal(9.75, b.MinX, 2);
        Assert.Equal(9.75, b.MinY, 2);
    }

    [Fact]
    public void HatchFill_HollowSquare_LeavesHoleUnburnedAndAddsBidirectionalOverscan()
    {
        var outer = new Polyline2D(new[]
        {
            new Point2D(0, 0), new Point2D(20, 0), new Point2D(20, 20), new Point2D(0, 20)
        }, isClosed: true);
        var innerHole = new Polyline2D(new[]
        {
            new Point2D(6, 6), new Point2D(14, 6), new Point2D(14, 14), new Point2D(6, 14)
        }, isClosed: true);

        var layer = new LaserLayer
        {
            Mode = LaserOperationMode.Fill,
            SpeedMmPerMin = 2000,
            PowerPercent = 50,
            HatchIntervalMm = 1.0,
            HatchAngleDeg = 0,
            OverscanMm = 2.0
        };
        var machine = new MachineProfile { MaxSValue = 1000 };
        var head = Point2D.Zero;

        var moves = HatchFillGenerator.GenerateHatchMoves(new[] { outer, innerHole }, layer, machine, ref head);

        var burnMoves = moves.Where(m => !m.IsTravel && !m.IsOverscan).ToList();
        var overscanMoves = moves.Where(m => m.IsOverscan).ToList();

        Assert.NotEmpty(burnMoves);
        Assert.NotEmpty(overscanMoves);
        Assert.All(overscanMoves, m => Assert.Equal(0, m.PowerS));
        Assert.All(burnMoves, m => Assert.Equal(500, m.PowerS));

        // Middle scanlines (y around 10) must split into two burn spans avoiding X=6..14
        var midRowSpans = burnMoves.Where(m => m.Start.Y > 8 && m.Start.Y < 12).ToList();
        Assert.True(midRowSpans.Count >= 4); // at least 2 rows * 2 spans per row
        foreach (var span in midRowSpans)
        {
            double minX = System.Math.Min(span.Start.X, span.End.X);
            double maxX = System.Math.Max(span.Start.X, span.End.X);
            bool leftSide = maxX <= 6.05;
            bool rightSide = minX >= 13.95;
            Assert.True(leftSide || rightSide, $"Burn span crossed hole: {minX}..{maxX}");
        }

        // Verify bidirectional alternation on non-hole rows (y < 5)
        var bottomSpans = burnMoves.Where(m => m.Start.Y < 5).OrderBy(m => m.Start.Y).ToList();
        Assert.True(bottomSpans.Count >= 2);
        bool firstDir = bottomSpans[0].End.X > bottomSpans[0].Start.X;
        bool secondDir = bottomSpans[1].End.X > bottomSpans[1].Start.X;
        Assert.NotEqual(firstDir, secondDir);
    }
}
