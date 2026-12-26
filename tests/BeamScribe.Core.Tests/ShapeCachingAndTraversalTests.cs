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
}
