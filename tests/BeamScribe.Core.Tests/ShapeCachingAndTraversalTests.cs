using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using Xunit;

namespace BeamScribe.Core.Tests;

public class ShapeCachingAndTraversalTests
{
    [Fact]
    public void EnumerateLeafShapesWithTransform_DoesNotClone_AndComposesNestedTransforms()
    {
        var rect = new RectangleShape
        {
            LocalWidth = 20,
            LocalHeight = 10,
            Transform = Matrix2D.CreateTranslation(5, 7)
        };
        var hiddenLine = new LineShape
        {
            X1 = 0,
            Y1 = 0,
            X2 = 10,
            Y2 = 10,
            IsVisible = false
        };
        var innerGroup = new GroupShape
        {
            Transform = Matrix2D.CreateRotationDegrees(90),
            Children = new List<ShapeItem> { rect, hiddenLine }
        };
        var outerGroup = new GroupShape
        {
            Transform = Matrix2D.CreateTranslation(100, 50),
            Children = new List<ShapeItem> { innerGroup }
        };

        var zeroCloneLeaves = outerGroup.EnumerateLeafShapesWithTransform().ToList();
        var bakedLeaves = outerGroup.EnumerateLeafShapes().ToList();

        Assert.Single(zeroCloneLeaves);
        Assert.Single(bakedLeaves);

        // Must yield the exact original leaf instance without cloning
        Assert.Same(rect, zeroCloneLeaves[0].Leaf);
        Assert.NotSame(rect, bakedLeaves[0]);

        // Composed world transform must match the baked transform
        var expectedTransform = bakedLeaves[0].Transform;
        var actualTransform = zeroCloneLeaves[0].WorldTransform;
        Assert.Equal(expectedTransform.M11, actualTransform.M11, 9);
        Assert.Equal(expectedTransform.M12, actualTransform.M12, 9);
        Assert.Equal(expectedTransform.M21, actualTransform.M21, 9);
        Assert.Equal(expectedTransform.M22, actualTransform.M22, 9);
        Assert.Equal(expectedTransform.Tx, actualTransform.Tx, 9);
        Assert.Equal(expectedTransform.Ty, actualTransform.Ty, 9);
    }

    [Fact]
    public void Polyline2D_Transform_PreservesCoordinatesAndDoesNotAliasSourceList()
    {
        var original = new Polyline2D(new[]
        {
            new Point2D(0, 0),
            new Point2D(10, 0),
            new Point2D(10, 5)
        }, isClosed: true);

        var transformed = original.Transform(Matrix2D.CreateTranslation(25, -10));

        Assert.True(transformed.IsClosed);
        Assert.Equal(3, transformed.Points.Count);
        Assert.Equal(new Point2D(25, -10), transformed.Points[0]);
        Assert.Equal(new Point2D(35, -10), transformed.Points[1]);
        Assert.Equal(new Point2D(35, -5), transformed.Points[2]);

        Assert.NotSame(original.Points, transformed.Points);
        Assert.Throws<NotSupportedException>(() => ((IList<Point2D>)transformed.Points)[0] = new Point2D(999, 999));
        Assert.Equal(new Point2D(0, 0), original.Points[0]);
    }

    [Fact]
    public void ShapeCaches_InvalidateAfterTransformAndGeometryEdits()
    {
        // LineShape
        var line = new LineShape { X1 = 0, Y1 = 0, X2 = 10, Y2 = 0 };
        Assert.Equal(10, line.GetWorldBounds().MaxX, 4);
        line.X2 = 30;
        Assert.Equal(30, line.GetWorldBounds().MaxX, 4);
        line.TranslateWorld(5, 2);
        Assert.Equal(35, line.GetWorldBounds().MaxX, 4);
        Assert.Equal(2, line.GetWorldBounds().MinY, 4);

        // RectangleShape
        var rect = new RectangleShape { LocalWidth = 20, LocalHeight = 10 };
        Assert.Equal(20, rect.GetWorldBounds().Width, 4);
        rect.LocalWidth = 45;
        Assert.Equal(45, rect.GetWorldBounds().Width, 4);
        rect.Transform = Matrix2D.CreateTranslation(12, 8);
        Assert.Equal(12, rect.GetWorldBounds().MinX, 4);
        Assert.Equal(8, rect.GetWorldBounds().MinY, 4);

        // EllipseShape
        var ellipse = new EllipseShape { LocalWidth = 20, LocalHeight = 10 };
        Assert.InRange(ellipse.GetWorldBounds().Width, 19.9, 20.0);
        ellipse.LocalHeight = 30;
        Assert.InRange(ellipse.GetWorldBounds().Height, 29.9, 30.0);

        // PathShape (both reassignment and in-place SubPaths.Add)
        var path = new PathShape
        {
            SubPaths = new List<Polyline2D>
            {
                new(new[] { new Point2D(0, 0), new Point2D(10, 0) }, isClosed: false)
            }
        };
        Assert.Equal(10, path.GetWorldBounds().MaxX, 4);
        path.SubPaths.Add(new Polyline2D(new[] { new Point2D(0, 0), new Point2D(50, 20) }, isClosed: false));
        Assert.Equal(50, path.GetWorldBounds().MaxX, 4);
        Assert.Equal(20, path.GetWorldBounds().MaxY, 4);

        // GroupShape (child mutation, visibility toggle, group transform)
        var child = new RectangleShape { LocalWidth = 10, LocalHeight = 10 };
        var group = new GroupShape { Children = new List<ShapeItem> { child } };
        Assert.Equal(10, group.GetWorldBounds().MaxX, 4);
        Assert.True(group.HitTest(new Point2D(5, 5), 1.0));

        child.TranslateWorld(40, 0);
        Assert.Equal(50, group.GetWorldBounds().MaxX, 4);
        Assert.False(group.HitTest(new Point2D(5, 5), 1.0));
        Assert.True(group.HitTest(new Point2D(45, 5), 1.0));

        child.IsVisible = false;
        Assert.True(group.GetWorldBounds().IsEmpty);
        Assert.False(group.HitTest(new Point2D(45, 5), 1.0));

        child.IsVisible = true;
        group.TranslateWorld(100, 20);
        Assert.Equal(150, group.GetWorldBounds().MaxX, 4);
        Assert.Equal(30, group.GetWorldBounds().MaxY, 4);
        Assert.True(group.HitTest(new Point2D(145, 25), 1.0));
    }

    [Fact]
    public void TextShape_RetainsCachedOutlines_AcrossAlternatingRenderAndHitTestTolerances()
    {
        var text = new TextShape
        {
            Text = "BEAM",
            FontFamily = "Arial",
            FontSizeMm = 20,
            Transform = Matrix2D.CreateTranslation(10, 10)
        };

        var bounds = text.GetWorldBounds(0.05);
        var center = bounds.Center;

        // Alternate between render tolerance (0.08) and hit-test tolerance (0.05) many times.
        for (int i = 0; i < 20; i++)
        {
            var renderPolys = text.GetCachedWorldPolylines(text.Transform, 0.08);
            Assert.NotEmpty(renderPolys);
            Assert.True(text.HitTest(center, 2.0));
        }

        // Local outlines should have been built at most twice (once for 0.05, once for 0.08), never thrashed.
        Assert.Equal(2, text.LocalOutlineBuildCount);

        // Moving the text should invalidate world cache without rebuilding local outlines.
        text.TranslateWorld(30, 15);
        Assert.NotEmpty(text.GetCachedWorldPolylines(text.Transform, 0.08));
        Assert.True(text.HitTest(new Point2D(center.X + 30, center.Y + 15), 2.0));
        Assert.Equal(2, text.LocalOutlineBuildCount);

        // Changing text content must invalidate local outlines and rebuild.
        text.Text = "A";
        var updatedBounds = text.GetWorldBounds(0.05);
        Assert.True(updatedBounds.Width < bounds.Width * 0.5);
        Assert.Equal(3, text.LocalOutlineBuildCount);
    }

    [Fact]
    public void GroupShape_HitTest_500Children_MatchesBakedLeavesAndMeetsPerformanceTarget()
    {
        var group = new GroupShape
        {
            Transform = Matrix2D.CreateTranslation(15, 20)
        };

        // Build a 500-child group (25x20 grid of shapes)
        for (int i = 0; i < 500; i++)
        {
            int col = i % 25;
            int row = i / 25;
            ShapeItem child = (i % 3) switch
            {
                0 => new RectangleShape
                {
                    LocalWidth = 8,
                    LocalHeight = 6,
                    Transform = Matrix2D.CreateTranslation(col * 12, row * 10)
                },
                1 => new EllipseShape
                {
                    LocalWidth = 8,
                    LocalHeight = 6,
                    Transform = Matrix2D.CreateTranslation(col * 12, row * 10)
                },
                _ => new PathShape
                {
                    SubPaths = new List<Polyline2D>
                    {
                        new(new[]
                        {
                            new Point2D(0, 0),
                            new Point2D(8, 0),
                            new Point2D(4, 6)
                        }, isClosed: true)
                    },
                    Transform = Matrix2D.CreateTranslation(col * 12, row * 10)
                }
            };
            group.Children.Add(child);
        }

        // Generate 100 deterministic query points across the group area
        var queries = new Point2D[100];
        for (int i = 0; i < queries.Length; i++)
        {
            double x = 15 + (i % 10) * 30.0 + 4.0;
            double y = 20 + (i / 10) * 20.0 + 3.0;
            queries[i] = new Point2D(x, y);
        }

        // Verify exact equivalence against baked leaf hit-testing
        var bakedLeaves = group.EnumerateLeafShapes().ToList();
        int expectedHits = 0;
        int actualHits = 0;
        for (int i = 0; i < queries.Length; i++)
        {
            bool expected = bakedLeaves.Any(l => l.HitTest(queries[i], 2.0));
            bool actual = group.HitTest(queries[i], 2.0);
            Assert.Equal(expected, actual);
            if (expected) expectedHits++;
            if (actual) actualHits++;
        }
        Assert.True(actualHits > 0);
        Assert.Equal(expectedHits, actualHits);

        // Warmup + measure 100 HitTest calls (median of 5 runs)
        var samplesMs = new double[5];
        for (int run = 0; run < samplesMs.Length; run++)
        {
            var sw = Stopwatch.StartNew();
            int hits = 0;
            for (int i = 0; i < queries.Length; i++)
            {
                if (group.HitTest(queries[i], 2.0)) hits++;
            }
            sw.Stop();
            Assert.Equal(expectedHits, hits);
            samplesMs[run] = sw.Elapsed.TotalMilliseconds;
        }

        Array.Sort(samplesMs);
        double medianMs = samplesMs[samplesMs.Length / 2];

        // Must be at least 10x faster than 98.84 ms baseline (< 9.88 ms)
        Assert.True(medianMs < 9.88, $"Expected 100 GroupShape.HitTest calls < 9.88 ms, actual median: {medianMs:F3} ms");
    }

    [Fact]
    public void Polyline2D_GetTransformedBounds_MatchesTransformGetBounds()
    {
        var poly = new Polyline2D(new[]
        {
            new Point2D(-3.5, 2.0),
            new Point2D(12.25, -4.5),
            new Point2D(7.0, 18.75)
        }, isClosed: true);

        var matrices = new[]
        {
            Matrix2D.Identity,
            Matrix2D.CreateTranslation(15.5, -22.25),
            Matrix2D.CreateScale(2.5, -1.5),
            Matrix2D.CreateRotationDegrees(37.5),
            Matrix2D.Multiply(Matrix2D.CreateTranslation(10, 20), Matrix2D.CreateRotationDegrees(123.0))
        };

        foreach (var m in matrices)
        {
            var expected = poly.Transform(m).GetBounds();
            var actual = poly.GetTransformedBounds(m);
            Assert.Equal(expected.MinX, actual.MinX, 9);
            Assert.Equal(expected.MinY, actual.MinY, 9);
            Assert.Equal(expected.MaxX, actual.MaxX, 9);
            Assert.Equal(expected.MaxY, actual.MaxY, 9);
        }

        var empty = new Polyline2D(Array.Empty<Point2D>(), isClosed: false);
        Assert.True(empty.GetTransformedBounds(Matrix2D.CreateTranslation(10, 10)).IsEmpty);
    }

    [Fact]
    public void ShapeItem_GetWorldBounds_DoesNotPopulatePolylines_AndClearsStalePolylinesOnTransformChange()
    {
        var subPath = new Polyline2D(new[]
        {
            new Point2D(0, 0),
            new Point2D(10, 0),
            new Point2D(10, 5)
        }, isClosed: true);
        var shape = new PathShape
        {
            SubPaths = new List<Polyline2D> { subPath },
            Transform = Matrix2D.CreateTranslation(4, 6)
        };

        // Bounds-only query must not populate cached world polylines.
        var initialBounds = shape.GetWorldBounds(shape.Transform, 0.05);
        Assert.Equal(4.0, initialBounds.MinX, 6);
        Assert.Equal(6.0, initialBounds.MinY, 6);
        Assert.Equal(14.0, initialBounds.MaxX, 6);
        Assert.Equal(11.0, initialBounds.MaxY, 6);
        Assert.False(shape.HasCachedWorldPolylines(0.05));

        // Explicit world polyline query populates the polyline cache.
        var t1Polys = shape.GetCachedWorldPolylines(shape.Transform, 0.05);
        Assert.True(shape.HasCachedWorldPolylines(0.05));
        Assert.Equal(new Point2D(4, 6), t1Polys[0].Points[0]);

        // Querying GetWorldBounds with a different transform must clear stale polylines.
        var t2 = Matrix2D.CreateTranslation(50, 80);
        var t2Bounds = shape.GetWorldBounds(t2, 0.05);
        Assert.Equal(50.0, t2Bounds.MinX, 6);
        Assert.Equal(80.0, t2Bounds.MinY, 6);
        Assert.Equal(60.0, t2Bounds.MaxX, 6);
        Assert.Equal(85.0, t2Bounds.MaxY, 6);
        Assert.False(shape.HasCachedWorldPolylines(0.05));

        // Subsequent polyline query with t2 must recompute for t2 (not return stale t1 polylines).
        var t2Polys = shape.GetCachedWorldPolylines(t2, 0.05);
        Assert.True(shape.HasCachedWorldPolylines(0.05));
        Assert.Equal(new Point2D(50, 80), t2Polys[0].Points[0]);
    }

    [Fact]
    public void ShapeItem_GetCachedWorldPolylines_Identity_ReusesPolylineReferencesWithoutAliasingSubPaths()
    {
        var p1 = new Polyline2D(new[] { new Point2D(1, 2), new Point2D(11, 12) }, isClosed: false);
        var p2 = new Polyline2D(new[] { new Point2D(3, 4), new Point2D(13, 14) }, isClosed: true);
        var subPaths = new List<Polyline2D> { p1, p2 };
        var shape = new PathShape
        {
            SubPaths = subPaths,
            Transform = Matrix2D.Identity
        };

        var cached = shape.GetCachedWorldPolylines(Matrix2D.Identity, 0.05);

        Assert.NotSame(subPaths, cached);
        Assert.Equal(2, cached.Count);
        Assert.Same(p1, cached[0]);
        Assert.Same(p2, cached[1]);

        var bounds = shape.GetWorldBounds(Matrix2D.Identity, 0.05);
        Assert.Equal(1.0, bounds.MinX, 6);
        Assert.Equal(2.0, bounds.MinY, 6);
        Assert.Equal(13.0, bounds.MaxX, 6);
        Assert.Equal(14.0, bounds.MaxY, 6);
    }

    private sealed class DummyCacheEntry
    {
        public int Value { get; set; }
    }

    [Fact]
    public void ToleranceCache_PrimarySlotReuse_HandlesDefaultZeroAndStandardTolerances()
    {
        ToleranceCache<DummyCacheEntry> cache = default;

        // Default-initialized struct must not falsely match 0.0 before first populate.
        Assert.False(cache.TryGetValue(0.0, out _));

        var zeroEntry = cache.GetOrCreate(0.0);
        zeroEntry.Value = 42;

        Assert.Same(zeroEntry, cache.GetOrCreate(0.0));
        Assert.True(cache.TryGetValue(0.0, out var foundZero));
        Assert.Same(zeroEntry, foundZero);
        Assert.Equal(42, foundZero.Value);
    }

    [Fact]
    public void ToleranceCache_MultiToleranceOverflow_StoresAndReusesIndependentEntries()
    {
        ToleranceCache<DummyCacheEntry> cache = default;

        var primary = cache.GetOrCreate(0.05);
        var secondary = cache.GetOrCreate(0.08);
        var tertiary = cache.GetOrCreate(0.25);

        Assert.NotSame(primary, secondary);
        Assert.NotSame(primary, tertiary);
        Assert.NotSame(secondary, tertiary);

        Assert.Same(primary, cache.GetOrCreate(0.05));
        Assert.Same(secondary, cache.GetOrCreate(0.08));
        Assert.Same(tertiary, cache.GetOrCreate(0.25));

        Assert.True(cache.TryGetValue(0.05, out var foundPrimary));
        Assert.Same(primary, foundPrimary);
        Assert.True(cache.TryGetValue(0.08, out var foundSecondary));
        Assert.Same(secondary, foundSecondary);
        Assert.True(cache.TryGetValue(0.25, out var foundTertiary));
        Assert.Same(tertiary, foundTertiary);
        Assert.False(cache.TryGetValue(1.0, out _));
    }

    [Fact]
    public void ToleranceCache_NaNLookup_HandlesPrimaryAndOverflowWithoutThrowing()
    {
        // When primary slot is already populated with a finite tolerance, NaN goes to overflow and is reused.
        ToleranceCache<DummyCacheEntry> populatedCache = default;
        var primary = populatedCache.GetOrCreate(0.05);
        var nanOverflow1 = populatedCache.GetOrCreate(double.NaN);
        var nanOverflow2 = populatedCache.GetOrCreate(double.NaN);

        Assert.NotSame(primary, nanOverflow1);
        Assert.Same(nanOverflow1, nanOverflow2);
        Assert.True(populatedCache.TryGetValue(double.NaN, out var foundNan));
        Assert.Same(nanOverflow1, foundNan);

        // When NaN is the very first lookup on an empty cache, primary slot does not match NaN == NaN,
        // so the second lookup populates the overflow slot and subsequent lookups reuse it.
        ToleranceCache<DummyCacheEntry> emptyCache = default;
        var firstNan = emptyCache.GetOrCreate(double.NaN);
        var secondNan = emptyCache.GetOrCreate(double.NaN);
        var thirdNan = emptyCache.GetOrCreate(double.NaN);

        Assert.NotSame(firstNan, secondNan);
        Assert.Same(secondNan, thirdNan);
    }

    [Fact]
    public void ToleranceCache_Clear_ResetsPrimaryAndOverflowEntries()
    {
        ToleranceCache<DummyCacheEntry> cache = default;

        var primaryBefore = cache.GetOrCreate(0.05);
        var overflowBefore = cache.GetOrCreate(0.08);
        Assert.NotSame(primaryBefore, overflowBefore);

        cache.Clear();

        Assert.False(cache.TryGetValue(0.05, out _));
        Assert.False(cache.TryGetValue(0.08, out _));

        // After Clear(), new entries must be allocated for both primary and overflow tolerances.
        var primaryAfter = cache.GetOrCreate(0.08);
        var overflowAfter = cache.GetOrCreate(0.05);

        Assert.NotSame(primaryBefore, primaryAfter);
        Assert.NotSame(overflowBefore, primaryAfter);
        Assert.NotSame(primaryBefore, overflowAfter);
        Assert.NotSame(overflowBefore, overflowAfter);

        Assert.Same(primaryAfter, cache.GetOrCreate(0.08));
        Assert.Same(overflowAfter, cache.GetOrCreate(0.05));
    }
}
