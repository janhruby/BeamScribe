using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;
using Clipper2Lib;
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
    public void KerfOffset_DirectCallerWithUnnormalizedHollowSquare_NormalizesWindingBeforeInflating()
    {
        // Both outer and inner rings use the same (unnormalized) winding; EvenOdd union must
        // orient the outer ring positively (expanded outward) and the inner hole negatively
        // (shrunk inward) before inflating.
        var outer = new Polyline2D(new[]
        {
            new Point2D(10, 10),
            new Point2D(30, 10),
            new Point2D(30, 30),
            new Point2D(10, 30)
        }, isClosed: true);
        var innerHole = new Polyline2D(new[]
        {
            new Point2D(16, 16),
            new Point2D(24, 16),
            new Point2D(24, 24),
            new Point2D(16, 24)
        }, isClosed: true);

        var rawPaths = Clipper2Helper.ToPaths64(new[] { outer, innerHole });
        var expanded = Clipper2Helper.ApplyKerfOffset(rawPaths, kerfMm: 0.25);
        var outPolys = Clipper2Helper.ToPolylines2D(expanded, isClosed: true);

        Assert.Equal(2, outPolys.Count);
        var orderedByWidth = outPolys.OrderBy(p => p.GetBounds().Width).ToList();
        var holeBounds = orderedByWidth[0].GetBounds();
        var outerBounds = orderedByWidth[1].GetBounds();

        // Outer ring expands outward by 0.25mm on each side: [9.75, 30.25] (width/height = 20.5)
        Assert.Equal(20.5, outerBounds.Width, 2);
        Assert.Equal(20.5, outerBounds.Height, 2);
        Assert.Equal(9.75, outerBounds.MinX, 2);
        Assert.Equal(9.75, outerBounds.MinY, 2);

        // Inner hole shrinks inward by 0.25mm on each side: [16.25, 23.75] (width/height = 7.5)
        Assert.Equal(7.5, holeBounds.Width, 2);
        Assert.Equal(7.5, holeBounds.Height, 2);
        Assert.Equal(16.25, holeBounds.MinX, 2);
        Assert.Equal(16.25, holeBounds.MinY, 2);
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

        var moves = HatchFillGenerator.GenerateHatchMoves(new[] { outer, innerHole }, layer, machine, ref head, cancellationToken: TestContext.Current.CancellationToken);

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

    [Theory]
    [InlineData(0.0, 0.001)]
    [InlineData(30.0, 0.0015)]
    [InlineData(45.0, 0.001)]
    [InlineData(90.0, 0.001)]
    [InlineData(-37.0, 0.0015)]
    public void HatchFill_RotatedAngles_MatchesClipper2ReferenceWithinTolerance(double angleDeg, double toleranceMm)
    {
        var outer = CreateRect(10, 10, 30, 20);
        var hole = CreateRect(18, 15, 10, 8);

        var layer = new LaserLayer
        {
            Mode = LaserOperationMode.Fill,
            SpeedMmPerMin = 2400,
            PowerPercent = 65,
            HatchIntervalMm = 1.0,
            HatchAngleDeg = angleDeg,
            OverscanMm = 2.0,
            KerfOffsetMm = 0.0
        };

        AssertMatchesClipperReference(new[] { outer, hole }, layer, toleranceMm);
    }

    [Fact]
    public void HatchFill_ConcavePolygon_MatchesClipper2Reference()
    {
        // U-shaped concave polygon with two vertical arms and a horizontal base
        var uShape = new Polyline2D(new[]
        {
            new Point2D(0, 0),
            new Point2D(24, 0),
            new Point2D(24, 20),
            new Point2D(18, 20),
            new Point2D(18, 6),
            new Point2D(6, 6),
            new Point2D(6, 20),
            new Point2D(0, 20)
        }, isClosed: true);

        var layer = new LaserLayer
        {
            Mode = LaserOperationMode.Fill,
            SpeedMmPerMin = 2000,
            PowerPercent = 50,
            HatchIntervalMm = 1.0,
            HatchAngleDeg = 0,
            OverscanMm = 1.5
        };

        var moves = AssertMatchesClipperReference(new[] { uShape }, layer);
        var upperBurns = moves.Where(m => !m.IsTravel && !m.IsOverscan && m.Start.Y > 8.0).ToList();
        Assert.NotEmpty(upperBurns);
        Assert.All(upperBurns, m =>
        {
            double minX = Math.Min(m.Start.X, m.End.X);
            double maxX = Math.Max(m.Start.X, m.End.X);
            Assert.True(maxX <= 6.01 || minX >= 17.99, $"Burn crossed concave notch: {minX}..{maxX}");
        });
    }

    [Fact]
    public void HatchFill_NestedHoleWithInnerIsland_RespectsEvenOddAndMatchesClipper2Reference()
    {
        var outer = CreateRect(0, 0, 30, 30);
        var hole = CreateRect(5, 5, 20, 20);
        var island = CreateRect(11, 11, 8, 8);

        var layer = new LaserLayer
        {
            Mode = LaserOperationMode.Fill,
            SpeedMmPerMin = 2000,
            PowerPercent = 70,
            HatchIntervalMm = 1.0,
            HatchAngleDeg = 0,
            OverscanMm = 1.0
        };

        var moves = AssertMatchesClipperReference(new[] { outer, hole, island }, layer);
        var centerRowBurns = moves
            .Where(m => !m.IsTravel && !m.IsOverscan && Math.Abs(m.Start.Y - 14.5) < 0.1)
            .ToList();

        // Center scanline must produce 3 segments: [0,5], [11,19], [25,30]
        Assert.Equal(3, centerRowBurns.Count);
    }

    [Theory]
    [InlineData(0.25)]
    [InlineData(-0.25)]
    public void HatchFill_PositiveAndNegativeKerfOffsets_MatchClipper2Reference(double kerfMm)
    {
        var outer = CreateRect(5, 5, 20, 20);
        var hole = CreateRect(11, 11, 8, 8);

        var layer = new LaserLayer
        {
            Mode = LaserOperationMode.Fill,
            SpeedMmPerMin = 2200,
            PowerPercent = 55,
            HatchIntervalMm = 1.0,
            HatchAngleDeg = 20,
            OverscanMm = 1.5,
            KerfOffsetMm = kerfMm
        };

        // At 20 deg, Clipper2's rotated Point64 vertex quantization introduces up to ~0.0005*(1+cot(20 deg))+0.0005 ~= 0.0024 mm error.
        AssertMatchesClipperReference(new[] { outer, hole }, layer, toleranceMm: 0.0025);
    }

    [Fact]
    public void HatchFill_NegativeKerfEliminatesSmallPolygon_ReturnsEmpty()
    {
        var tinySquare = CreateRect(0, 0, 1.0, 1.0);
        var layer = new LaserLayer
        {
            Mode = LaserOperationMode.Fill,
            SpeedMmPerMin = 2000,
            PowerPercent = 50,
            HatchIntervalMm = 0.2,
            KerfOffsetMm = -1.0,
            OverscanMm = 1.0
        };
        var machine = new MachineProfile { MaxSValue = 1000 };
        var head = Point2D.Zero;

        var moves = HatchFillGenerator.GenerateHatchMoves(new[] { tinySquare }, layer, machine, ref head, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Empty(moves);
    }

    [Fact]
    public void HatchFill_HorizontalEdgesAndExactVertexGrazes_HandleHalfOpenRuleCleanly()
    {
        // Diamond whose horizontal midline is at y = 5.5 and top/bottom tips are at y = 0.5 and y = 10.5.
        // With interval = 1.0 and minY = 0.5, scanlines are y = 1.0, 2.0, ..., 10.0.
        // Add a stepped polygon with horizontal edges at y = 3.0 and y = 7.0 and vertices directly on scanlines.
        var diamond = new Polyline2D(new[]
        {
            new Point2D(5, 0),
            new Point2D(10, 5.5),
            new Point2D(5, 11),
            new Point2D(0, 5.5)
        }, isClosed: true);

        var stepped = new Polyline2D(new[]
        {
            new Point2D(15, 0),
            new Point2D(25, 0),
            new Point2D(25, 3.5),
            new Point2D(20, 3.5),
            new Point2D(20, 7.5),
            new Point2D(25, 7.5),
            new Point2D(25, 11),
            new Point2D(15, 11)
        }, isClosed: true);

        var layer = new LaserLayer
        {
            Mode = LaserOperationMode.Fill,
            SpeedMmPerMin = 2000,
            PowerPercent = 50,
            HatchIntervalMm = 1.0,
            HatchAngleDeg = 0,
            OverscanMm = 0.0
        };

        // Scanlines are at y = 0.5, 1.5, 2.5, 3.5, 4.5, 5.5, 6.5, 7.5, 8.5, 9.5, 10.5
        // hitting the exact diamond side vertices at y = 5.5 and the exact horizontal edges at y = 3.5 and y = 7.5.
        var machine = new MachineProfile { MaxSValue = 1000, TravelSpeedEstimateMmPerMin = 6000 };
        var head = Point2D.Zero;
        var moves = HatchFillGenerator.GenerateHatchMoves(new[] { diamond, stepped }, layer, machine, ref head, cancellationToken: TestContext.Current.CancellationToken);
        var burnMoves = moves.Where(m => !m.IsTravel && !m.IsOverscan).ToList();

        // Every scanline from 0.5 to 10.5 hits both diamond and stepped -> 11 rows * 2 spans = 22 burn moves.
        Assert.Equal(22, burnMoves.Count);

        // At y = 5.5, diamond must produce a single full-width span [0, 10] without double-counting vertices.
        var diamondMidBurns = burnMoves
            .Where(m => Math.Abs(m.Start.Y - 5.5) < 1e-4 && Math.Min(m.Start.X, m.End.X) < 12.0)
            .ToList();
        Assert.Single(diamondMidBurns);
        Assert.Equal(0.0, Math.Min(diamondMidBurns[0].Start.X, diamondMidBurns[0].End.X), 3);
        Assert.Equal(10.0, Math.Max(diamondMidBurns[0].Start.X, diamondMidBurns[0].End.X), 3);

        // Under the half-open [YMin, YMax) rule:
        // - At y = 3.5, the lower edge ending at YMax=3.5 is excluded and the upper edge starting at YMin=3.5 is included -> [15, 20].
        // - At y = 7.5, the middle edge ending at YMax=7.5 is excluded and the upper edge starting at YMin=7.5 is included -> [15, 25].
        var steppedAt35 = burnMoves.Single(m => Math.Abs(m.Start.Y - 3.5) < 1e-4 && Math.Min(m.Start.X, m.End.X) > 12.0);
        Assert.Equal(15.0, Math.Min(steppedAt35.Start.X, steppedAt35.End.X), 3);
        Assert.Equal(20.0, Math.Max(steppedAt35.Start.X, steppedAt35.End.X), 3);

        var steppedAt75 = burnMoves.Single(m => Math.Abs(m.Start.Y - 7.5) < 1e-4 && Math.Min(m.Start.X, m.End.X) > 12.0);
        Assert.Equal(15.0, Math.Min(steppedAt75.Start.X, steppedAt75.End.X), 3);
        Assert.Equal(25.0, Math.Max(steppedAt75.Start.X, steppedAt75.End.X), 3);
    }

    [Fact]
    public void HatchFill_VerticalGapBetweenDisjointShapes_PreservesBidirectionalAlternation()
    {
        // Two 2mm-tall rectangles separated by an odd-number-of-scanlines vertical gap (y in [0,2] and [7,9]).
        // With interval = 1.0, rows are y = 0.5, 1.5 (bottom rect), empty rows 2.5..6.5 (5 empty rows),
        // then y = 7.5, 8.5 (top rect). Empty rows must NOT invert the alternation direction.
        var bottom = CreateRect(0, 0, 10, 2);
        var top = CreateRect(0, 7, 10, 2);

        var layer = new LaserLayer
        {
            Mode = LaserOperationMode.Fill,
            SpeedMmPerMin = 2000,
            PowerPercent = 50,
            HatchIntervalMm = 1.0,
            HatchAngleDeg = 0,
            OverscanMm = 1.0
        };

        var moves = AssertMatchesClipperReference(new[] { bottom, top }, layer);
        var burns = moves.Where(m => !m.IsTravel && !m.IsOverscan).ToList();
        Assert.Equal(4, burns.Count);

        // Row 0 (y=0.5): L->R, Row 1 (y=1.5): R->L, Row 2 (y=7.5): L->R, Row 3 (y=8.5): R->L
        Assert.True(burns[0].End.X > burns[0].Start.X);
        Assert.True(burns[1].End.X < burns[1].Start.X);
        Assert.True(burns[2].End.X > burns[2].Start.X);
        Assert.True(burns[3].End.X < burns[3].Start.X);
    }

    [Fact]
    public void HatchFill_ZeroOverscan_EmitsNoOverscanMovesAndMatchesClipper2Reference()
    {
        var square = CreateRect(0, 0, 12, 12);
        var layer = new LaserLayer
        {
            Mode = LaserOperationMode.Fill,
            SpeedMmPerMin = 2000,
            PowerPercent = 80,
            HatchIntervalMm = 1.5,
            HatchAngleDeg = 15,
            OverscanMm = 0.0
        };

        var moves = AssertMatchesClipperReference(new[] { square }, layer);
        Assert.DoesNotContain(moves, m => m.IsOverscan);
        Assert.Contains(moves, m => !m.IsTravel && !m.IsOverscan);
    }

    [Fact]
    public void HatchFill_CancellationBeforePolylineValidation_ThrowsOperationCanceledException()
    {
        using var cts = new CancellationTokenSource();

        // Cancel during polyline enumeration so PrepareHatchPlan passes its initial
        // cancellation check and must propagate the token into ValidatePolylines.
        // Yield a non-finite point so omitting the token would throw ToolpathLimitExceededException.
        IEnumerable<Polyline2D> PolylinesCancellingBeforeValidation()
        {
            cts.Cancel();
            yield return new Polyline2D(new[]
            {
                new Point2D(double.NaN, 0),
                new Point2D(10, 0),
                new Point2D(10, 10),
                new Point2D(0, 10)
            }, isClosed: true);
        }

        var layer = new LaserLayer
        {
            Mode = LaserOperationMode.Fill,
            SpeedMmPerMin = 2000,
            PowerPercent = 50,
            HatchIntervalMm = 1.0,
            HatchAngleDeg = 0,
            OverscanMm = 0.0
        };
        var machine = new MachineProfile { MaxSValue = 1000, TravelSpeedEstimateMmPerMin = 6000 };
        var head = Point2D.Zero;

        Assert.Throws<OperationCanceledException>(() =>
            HatchFillGenerator.GenerateHatchMoves(
                PolylinesCancellingBeforeValidation(),
                layer,
                machine,
                ref head,
                cancellationToken: cts.Token));
    }

    private static Polyline2D CreateRect(double x, double y, double width, double height)
    {
        return new Polyline2D(new[]
        {
            new Point2D(x, y),
            new Point2D(x + width, y),
            new Point2D(x + width, y + height),
            new Point2D(x, y + height)
        }, isClosed: true);
    }

    private static List<ToolpathMove> AssertMatchesClipperReference(
        IReadOnlyList<Polyline2D> polylines,
        LaserLayer layer,
        double toleranceMm = 0.001)
    {
        var machine = new MachineProfile { MaxSValue = 1000, TravelSpeedEstimateMmPerMin = 6000 };
        var actualHead = Point2D.Zero;
        var actualMoves = HatchFillGenerator.GenerateHatchMoves(polylines, layer, machine, ref actualHead);

        var expectedMoves = GenerateReferenceClipperMoves(polylines, layer, machine);

        Assert.Equal(expectedMoves.Count, actualMoves.Count);
        for (int i = 0; i < expectedMoves.Count; i++)
        {
            var exp = expectedMoves[i];
            var act = actualMoves[i];
            Assert.Equal(exp.IsTravel, act.IsTravel);
            Assert.Equal(exp.IsOverscan, act.IsOverscan);
            Assert.Equal(exp.PowerS, act.PowerS);
            Assert.Equal(exp.FeedRate, act.FeedRate);
            Assert.True(
                exp.Start.DistanceTo(act.Start) <= toleranceMm,
                $"Move {i} Start mismatch: expected {exp.Start}, got {act.Start} (dist={exp.Start.DistanceTo(act.Start):F6} mm)");
            Assert.True(
                exp.End.DistanceTo(act.End) <= toleranceMm,
                $"Move {i} End mismatch: expected {exp.End}, got {act.End} (dist={exp.End.DistanceTo(act.End):F6} mm)");
        }

        return actualMoves;
    }

    private static List<ToolpathMove> GenerateReferenceClipperMoves(
        IReadOnlyList<Polyline2D> closedPolylines,
        LaserLayer layer,
        MachineProfile profile)
    {
        var normalized = Clipper2Helper.NormalizeClosedPolygons(closedPolylines);
        if (Math.Abs(layer.KerfOffsetMm) > 1e-5)
        {
            normalized = Clipper2Helper.ApplyKerfOffset(normalized, layer.KerfOffsetMm);
        }
        if (normalized.Count == 0) return new List<ToolpathMove>();

        var polys = Clipper2Helper.ToPolylines2D(normalized, isClosed: true);
        if (polys.Count == 0) return new List<ToolpathMove>();

        var toLocal = Matrix2D.CreateRotationDegrees(-layer.HatchAngleDeg);
        var toWorld = Matrix2D.CreateRotationDegrees(layer.HatchAngleDeg);

        var rotatedPolys = polys.Select(p => p.Transform(toLocal)).ToList();
        var rotatedBounds = Rect2D.Empty;
        foreach (var rp in rotatedPolys)
        {
            rotatedBounds = rotatedBounds.Union(rp.GetBounds());
        }

        double interval = Math.Max(ToolpathLimits.MinHatchIntervalMm, layer.HatchIntervalMm);
        double minX = rotatedBounds.MinX - 1.0;
        double maxX = rotatedBounds.MaxX + 1.0;
        double startY = rotatedBounds.MinY + interval * 0.5;
        double endY = rotatedBounds.MaxY;
        if (startY > endY) return new List<ToolpathMove>();

        int scanlineCount = (int)(Math.Floor((endY - startY) / interval) + 1.0);
        var scanlines = new Paths64(scanlineCount);
        long minXScaled = (long)Math.Round(minX * Clipper2Helper.Scale);
        long maxXScaled = (long)Math.Round(maxX * Clipper2Helper.Scale);
        for (int i = 0; i < scanlineCount; i++)
        {
            double y = startY + i * interval;
            if (y > endY) break;
            long iy = (long)Math.Round(y * Clipper2Helper.Scale);
            scanlines.Add(new Path64 { new Point64(minXScaled, iy), new Point64(maxXScaled, iy) });
        }

        var clipped = Clipper2Helper.ClipOpenScanlines(Clipper2Helper.ToPaths64(rotatedPolys), scanlines);
        var rows = new SortedDictionary<long, List<(double X1, double X2)>>();
        foreach (var seg in clipped)
        {
            if (seg.Count < 2) continue;
            long yKey = seg[0].Y;
            double x1 = seg[0].X / Clipper2Helper.Scale;
            double x2 = seg[^1].X / Clipper2Helper.Scale;
            if (Math.Abs(x2 - x1) < 1e-4) continue;

            if (!rows.TryGetValue(yKey, out var list))
            {
                list = new List<(double, double)>();
                rows[yKey] = list;
            }
            list.Add((Math.Min(x1, x2), Math.Max(x1, x2)));
        }

        int powerS = (int)Math.Round(Math.Clamp(layer.PowerPercent, 0, 100) / 100.0 * profile.MaxSValue);
        double feed = Math.Max(1.0, layer.SpeedMmPerMin);
        double overscan = Math.Max(ToolpathLimits.MinOverscanMm, layer.OverscanMm);
        bool hasOverscan = overscan > 1e-4;

        var moves = new List<ToolpathMove>();
        var headPos = Point2D.Zero;
        bool leftToRight = true;
        foreach (var (yKey, segments) in rows)
        {
            double yLocal = yKey / Clipper2Helper.Scale;
            segments.Sort((a, b) => a.X1.CompareTo(b.X1));
            if (!leftToRight) segments.Reverse();

            foreach (var (segLeft, segRight) in segments)
            {
                var localBurnStart = leftToRight ? new Point2D(segLeft, yLocal) : new Point2D(segRight, yLocal);
                var localBurnEnd = leftToRight ? new Point2D(segRight, yLocal) : new Point2D(segLeft, yLocal);
                double dir = leftToRight ? 1.0 : -1.0;
                var localLeadStart = hasOverscan ? new Point2D(localBurnStart.X - dir * overscan, yLocal) : localBurnStart;
                var localLeadEnd = hasOverscan ? new Point2D(localBurnEnd.X + dir * overscan, yLocal) : localBurnEnd;

                var worldLeadStart = toWorld.TransformPoint(localLeadStart);
                var worldBurnStart = toWorld.TransformPoint(localBurnStart);
                var worldBurnEnd = toWorld.TransformPoint(localBurnEnd);
                var worldLeadEnd = toWorld.TransformPoint(localLeadEnd);

                if (headPos.DistanceTo(worldLeadStart) > 1e-4)
                {
                    moves.Add(new ToolpathMove(headPos, worldLeadStart, IsTravel: true, IsOverscan: false, profile.TravelSpeedEstimateMmPerMin, 0, layer.Id));
                }
                if (hasOverscan)
                {
                    moves.Add(new ToolpathMove(worldLeadStart, worldBurnStart, IsTravel: false, IsOverscan: true, feed, 0, layer.Id));
                }
                moves.Add(new ToolpathMove(worldBurnStart, worldBurnEnd, IsTravel: false, IsOverscan: false, feed, powerS, layer.Id));
                if (hasOverscan)
                {
                    moves.Add(new ToolpathMove(worldBurnEnd, worldLeadEnd, IsTravel: false, IsOverscan: true, feed, 0, layer.Id));
                }
                headPos = worldLeadEnd;
            }

            leftToRight = !leftToRight;
        }

        return moves;
    }
}
