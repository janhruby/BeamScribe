using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;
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
    public void CloneWithNewIds_PreservesWarmWorldAndBoundsCaches_AcrossAllShapeTypes()
    {
        var line = new LineShape { X1 = 1, Y1 = 2, X2 = 25, Y2 = 14, Transform = Matrix2D.CreateTranslation(3, 4) };
        var rect = new RectangleShape { LocalWidth = 30, LocalHeight = 20, CornerRadius = 4, Transform = Matrix2D.CreateTranslation(5, 6) };
        var ellipse = new EllipseShape { LocalWidth = 24, LocalHeight = 16, Transform = Matrix2D.CreateTranslation(7, 8) };
        var path = new PathShape
        {
            Transform = Matrix2D.CreateTranslation(9, 10),
            SubPaths = new List<Polyline2D>
            {
                new(new[] { new Point2D(0, 0), new Point2D(15, 0), new Point2D(15, 12) }, isClosed: true)
            }
        };
        var text = new TextShape
        {
            Text = "CACHE",
            FontFamily = "Arial",
            FontSizeMm = 18,
            Transform = Matrix2D.CreateTranslation(11, 12)
        };

        // Warm primary (0.05) and secondary (0.08) tolerance caches on originals
        var linePolys = line.GetCachedWorldPolylines(line.Transform, 0.05);
        var rectPolys05 = rect.GetCachedWorldPolylines(rect.Transform, 0.05);
        var rectPolys08 = rect.GetCachedWorldPolylines(rect.Transform, 0.08);
        var ellipsePolys05 = ellipse.GetCachedWorldPolylines(ellipse.Transform, 0.05);
        var ellipsePolys08 = ellipse.GetCachedWorldPolylines(ellipse.Transform, 0.08);
        var pathPolys = path.GetCachedWorldPolylines(path.Transform, 0.05);
        var textPolys05 = text.GetCachedWorldPolylines(text.Transform, 0.05);
        var textPolys08 = text.GetCachedWorldPolylines(text.Transform, 0.08);
        Assert.Equal(2, text.LocalOutlineBuildCount);

        // Cached world polyline collections must be immutable
        Assert.Throws<NotSupportedException>(() => ((IList<Polyline2D>)pathPolys).Add(pathPolys[0]));

        // Clone each leaf shape and verify warm cache reuse (reference equality)
        var clonedLine = (LineShape)line.CloneWithNewIds(preserveIds: true);
        Assert.Same(linePolys, clonedLine.GetCachedWorldPolylines(clonedLine.Transform, 0.05));
        Assert.Equal(line.GetWorldBounds(0.05), clonedLine.GetWorldBounds(0.05));

        var clonedRect = (RectangleShape)rect.CloneWithNewIds(preserveIds: true);
        Assert.Same(rectPolys05, clonedRect.GetCachedWorldPolylines(clonedRect.Transform, 0.05));
        Assert.Same(rectPolys08, clonedRect.GetCachedWorldPolylines(clonedRect.Transform, 0.08));
        Assert.Equal(rect.GetWorldBounds(0.05), clonedRect.GetWorldBounds(0.05));

        var clonedEllipse = (EllipseShape)ellipse.CloneWithNewIds(preserveIds: true);
        Assert.Same(ellipsePolys05, clonedEllipse.GetCachedWorldPolylines(clonedEllipse.Transform, 0.05));
        Assert.Same(ellipsePolys08, clonedEllipse.GetCachedWorldPolylines(clonedEllipse.Transform, 0.08));
        Assert.Equal(ellipse.GetWorldBounds(0.05), clonedEllipse.GetWorldBounds(0.05));

        var clonedPath = (PathShape)path.CloneWithNewIds(preserveIds: true);
        Assert.Same(pathPolys, clonedPath.GetCachedWorldPolylines(clonedPath.Transform, 0.05));
        Assert.Equal(path.GetWorldBounds(0.05), clonedPath.GetWorldBounds(0.05));

        var clonedText = (TextShape)text.CloneWithNewIds(preserveIds: true);
        Assert.Same(textPolys05, clonedText.GetCachedWorldPolylines(clonedText.Transform, 0.05));
        Assert.Same(textPolys08, clonedText.GetCachedWorldPolylines(clonedText.Transform, 0.08));
        Assert.Equal(text.GetWorldBounds(0.05), clonedText.GetWorldBounds(0.05));
        Assert.Equal(0, clonedText.LocalOutlineBuildCount);

        // GroupShape: warm group and verify cloned children reuse warm caches without sharing child lists
        var groupChildRect = new RectangleShape { LocalWidth = 10, LocalHeight = 10, Transform = Matrix2D.CreateTranslation(2, 3) };
        var groupChildText = new TextShape { Text = "GRP", FontFamily = "Arial", FontSizeMm = 14, Transform = Matrix2D.CreateTranslation(20, 5) };
        var group = new GroupShape
        {
            Transform = Matrix2D.CreateTranslation(50, 40),
            Children = new List<ShapeItem> { groupChildRect, groupChildText }
        };
        var origGroupBounds = group.GetWorldBounds(0.05);
        var origGroupPolys = group.GetCachedWorldPolylines(group.Transform, 0.05);
        Assert.Equal(1, groupChildText.LocalOutlineBuildCount);

        var clonedGroup = (GroupShape)group.CloneWithNewIds(preserveIds: true);
        Assert.NotSame(group.Children, clonedGroup.Children);
        Assert.Equal(origGroupBounds, clonedGroup.GetWorldBounds(0.05));
        var clonedGroupPolys = clonedGroup.GetCachedWorldPolylines(clonedGroup.Transform, 0.05);
        Assert.Equal(origGroupPolys.Count, clonedGroupPolys.Count);
        for (int i = 0; i < origGroupPolys.Count; i++)
        {
            Assert.Same(origGroupPolys[i], clonedGroupPolys[i]);
        }

        var clonedGroupText = Assert.IsType<TextShape>(clonedGroup.Children[1]);
        Assert.Equal(0, clonedGroupText.LocalOutlineBuildCount);
    }

    [Fact]
    public void CloneWithNewIds_BidirectionalMutationIsolation_InvalidatesOnlyMutatedInstance()
    {
        static void AssertIsolatedMutation<T>(
            Func<T> factory,
            Action<T> mutate,
            Action<T, Rect2D, Rect2D> assertMutated) where T : ShapeItem
        {
            // Direction 1: mutate clone, original stays warm and unchanged
            var original = factory();
            var origPolys = original.GetCachedWorldPolylines(original.Transform, 0.05);
            var origBounds = original.GetWorldBounds(0.05);

            var clone = (T)original.CloneWithNewIds(preserveIds: true);
            Assert.Same(origPolys, clone.GetCachedWorldPolylines(clone.Transform, 0.05));

            mutate(clone);
            Assert.Same(origPolys, original.GetCachedWorldPolylines(original.Transform, 0.05));
            Assert.Equal(origBounds, original.GetWorldBounds(0.05));
            var clonePolysAfter = clone.GetCachedWorldPolylines(clone.Transform, 0.05);
            var cloneBoundsAfter = clone.GetWorldBounds(0.05);
            Assert.NotSame(origPolys, clonePolysAfter);
            assertMutated(clone, origBounds, cloneBoundsAfter);

            // Direction 2: mutate original, clone stays warm and unchanged
            var original2 = factory();
            var orig2Polys = original2.GetCachedWorldPolylines(original2.Transform, 0.05);
            var orig2Bounds = original2.GetWorldBounds(0.05);

            var clone2 = (T)original2.CloneWithNewIds(preserveIds: true);
            Assert.Same(orig2Polys, clone2.GetCachedWorldPolylines(clone2.Transform, 0.05));

            mutate(original2);
            Assert.Same(orig2Polys, clone2.GetCachedWorldPolylines(clone2.Transform, 0.05));
            Assert.Equal(orig2Bounds, clone2.GetWorldBounds(0.05));
            var orig2PolysAfter = original2.GetCachedWorldPolylines(original2.Transform, 0.05);
            var orig2BoundsAfter = original2.GetWorldBounds(0.05);
            Assert.NotSame(orig2Polys, orig2PolysAfter);
            assertMutated(original2, orig2Bounds, orig2BoundsAfter);
        }

        // LineShape properties
        AssertIsolatedMutation(
            () => new LineShape { X1 = 0, Y1 = 0, X2 = 10, Y2 = 5 },
            s => s.X2 = 40,
            (_, _, after) => Assert.Equal(40, after.MaxX, 4));
        AssertIsolatedMutation(
            () => new LineShape { X1 = 0, Y1 = 0, X2 = 10, Y2 = 5 },
            s => s.Y1 = -10,
            (_, _, after) => Assert.Equal(-10, after.MinY, 4));
        AssertIsolatedMutation(
            () => new LineShape { X1 = 0, Y1 = 0, X2 = 10, Y2 = 5 },
            s => s.TranslateWorld(20, 15),
            (_, _, after) => Assert.Equal(30, after.MaxX, 4));
        AssertIsolatedMutation(
            () => new LineShape { X1 = 0, Y1 = 0, X2 = 10, Y2 = 5 },
            s => s.IsVisible = false,
            (s, _, _) => Assert.False(s.IsVisible));

        // RectangleShape properties
        AssertIsolatedMutation(
            () => new RectangleShape { LocalWidth = 20, LocalHeight = 10, CornerRadius = 0 },
            s => s.LocalWidth = 50,
            (_, _, after) => Assert.Equal(50, after.Width, 4));
        AssertIsolatedMutation(
            () => new RectangleShape { LocalWidth = 20, LocalHeight = 10, CornerRadius = 0 },
            s => s.LocalHeight = 35,
            (_, _, after) => Assert.Equal(35, after.Height, 4));
        AssertIsolatedMutation(
            () => new RectangleShape { LocalWidth = 20, LocalHeight = 10, CornerRadius = 0 },
            s => s.CornerRadius = 3,
            (s, _, _) => Assert.True(s.GetCachedWorldPolylines(s.Transform, 0.05)[0].Points.Count > 4));

        // EllipseShape properties
        AssertIsolatedMutation(
            () => new EllipseShape { LocalWidth = 20, LocalHeight = 10 },
            s => s.LocalWidth = 44,
            (_, _, after) => Assert.InRange(after.Width, 43.5, 44.0));
        AssertIsolatedMutation(
            () => new EllipseShape { LocalWidth = 20, LocalHeight = 10 },
            s => s.LocalHeight = 36,
            (_, _, after) => Assert.InRange(after.Height, 35.5, 36.0));

        // PathShape reassignment
        AssertIsolatedMutation(
            () => new PathShape
            {
                SubPaths = new List<Polyline2D>
                {
                    new(new[] { new Point2D(0, 0), new Point2D(10, 0) }, isClosed: false)
                }
            },
            s => s.SubPaths = new List<Polyline2D>
            {
                new(new[] { new Point2D(0, 0), new Point2D(80, 30) }, isClosed: false)
            },
            (_, _, after) => Assert.Equal(80, after.MaxX, 4));

        // TextShape properties
        AssertIsolatedMutation(
            () => new TextShape { Text = "BEAM", FontFamily = "Arial", FontSizeMm = 20 },
            s => s.Text = "A",
            (_, before, after) => Assert.True(after.Width < before.Width * 0.5));
        AssertIsolatedMutation(
            () => new TextShape { Text = "BEAM", FontFamily = "Arial", FontSizeMm = 20 },
            s => s.FontSizeMm = 40,
            (_, before, after) => Assert.True(after.Height > before.Height * 1.5));
        AssertIsolatedMutation(
            () => new TextShape { Text = "BEAM", FontFamily = "Arial", FontSizeMm = 20 },
            s => s.IsBold = true,
            (s, _, _) => Assert.Equal(1, s.LocalOutlineBuildCount - (s.LocalOutlineBuildCount > 1 ? 1 : 0)));
        AssertIsolatedMutation(
            () => new TextShape { Text = "BEAM", FontFamily = "Arial", FontSizeMm = 20 },
            s => s.IsItalic = true,
            (s, _, _) => Assert.True(s.IsItalic));
        AssertIsolatedMutation(
            () => new TextShape { Text = "BEAM", FontFamily = "Arial", FontSizeMm = 20 },
            s => s.FontFamily = "Times New Roman",
            (s, _, _) => Assert.Equal("Times New Roman", s.FontFamily));

        // GroupShape child mutation & Children reassignment
        var group = new GroupShape
        {
            Children = new List<ShapeItem>
            {
                new RectangleShape { LocalWidth = 10, LocalHeight = 10 }
            }
        };
        var groupOrigBounds = group.GetWorldBounds(0.05);
        var clonedGroup = (GroupShape)group.CloneWithNewIds(preserveIds: true);
        Assert.Equal(groupOrigBounds, clonedGroup.GetWorldBounds(0.05));

        clonedGroup.Children[0].TranslateWorld(50, 0);
        Assert.Equal(10, group.GetWorldBounds(0.05).MaxX, 4);
        Assert.Equal(60, clonedGroup.GetWorldBounds(0.05).MaxX, 4);

        group.Children = new List<ShapeItem>
        {
            new RectangleShape { LocalWidth = 5, LocalHeight = 5 }
        };
        Assert.Equal(5, group.GetWorldBounds(0.05).MaxX, 4);
        Assert.Equal(60, clonedGroup.GetWorldBounds(0.05).MaxX, 4);
    }

    [Fact]
    public void PathShape_CloneWithNewIds_InPlaceSubPathsMutation_InvalidatesOnlyCloneViaGeometryStamp()
    {
        var original = new PathShape
        {
            SubPaths = new List<Polyline2D>
            {
                new(new[] { new Point2D(0, 0), new Point2D(10, 0) }, isClosed: false)
            }
        };
        var origPolys = original.GetCachedWorldPolylines(original.Transform, 0.05);
        var origBounds = original.GetWorldBounds(0.05);

        var clone = (PathShape)original.CloneWithNewIds(preserveIds: true);
        Assert.Same(origPolys, clone.GetCachedWorldPolylines(clone.Transform, 0.05));

        // Mutate clone.SubPaths in place without calling the setter
        clone.SubPaths.Add(new Polyline2D(new[] { new Point2D(0, 0), new Point2D(75, 25) }, isClosed: false));

        var clonePolys = clone.GetCachedWorldPolylines(clone.Transform, 0.05);
        var cloneBounds = clone.GetWorldBounds(0.05);
        Assert.NotSame(origPolys, clonePolys);
        Assert.Equal(2, clonePolys.Count);
        Assert.Equal(75, cloneBounds.MaxX, 4);
        Assert.Equal(25, cloneBounds.MaxY, 4);

        // Original remains completely untouched and warm
        Assert.Single(original.SubPaths);
        Assert.Same(origPolys, original.GetCachedWorldPolylines(original.Transform, 0.05));
        Assert.Equal(origBounds, original.GetWorldBounds(0.05));
    }

    [Fact]
    public void TextShape_AndPathShape_PreserveCachesAcrossCloneUndoGridArrayAndUngroup()
    {
        var doc = LaserDocument.CreateDefault();
        var layerId = doc.Layers[0].Id;

        var text = new TextShape
        {
            Name = "Title",
            LayerId = layerId,
            Text = "LASER",
            FontFamily = "Arial",
            FontSizeMm = 18,
            Transform = Matrix2D.CreateTranslation(5, 5)
        };
        var path = new PathShape
        {
            Name = "Square",
            LayerId = layerId,
            SubPaths = new List<Polyline2D>
            {
                new(new[] { new Point2D(0, 0), new Point2D(10, 0), new Point2D(10, 10), new Point2D(0, 10) }, isClosed: true)
            }
        };
        doc.Shapes.Add(text);
        doc.Shapes.Add(path);

        // Warm caches once
        var origTextPolys = text.GetCachedWorldPolylines(text.Transform, 0.05);
        var origPathPolys = path.GetCachedWorldPolylines(path.Transform, 0.05);
        Assert.Equal(1, text.LocalOutlineBuildCount);

        // 1. LaserDocument.Clone preserves world caches and text local outlines
        var docClone = doc.Clone();
        var clonedText = Assert.IsType<TextShape>(docClone.Shapes[0]);
        var clonedPath = Assert.IsType<PathShape>(docClone.Shapes[1]);
        Assert.Same(origTextPolys, clonedText.GetCachedWorldPolylines(clonedText.Transform, 0.05));
        Assert.Same(origPathPolys, clonedPath.GetCachedWorldPolylines(clonedPath.Transform, 0.05));
        Assert.Equal(0, clonedText.LocalOutlineBuildCount);

        // 2. Translating a cloned TextShape recomputes world transform without rebuilding local outlines
        var origBounds = clonedText.GetWorldBounds(0.05);
        clonedText.TranslateWorld(40, 25);
        var movedBounds = clonedText.GetWorldBounds(0.05);
        Assert.Equal(origBounds.MinX + 40, movedBounds.MinX, 4);
        Assert.Equal(origBounds.MinY + 25, movedBounds.MinY, 4);
        Assert.Equal(0, clonedText.LocalOutlineBuildCount);

        // 3. UndoRedoManager PushCheckpoint + Undo restores warm shapes without rebuilding caches
        var undo = new UndoRedoManager();
        undo.PushCheckpoint("MovePath", doc);
        path.TranslateWorld(100, 0);
        text.TranslateWorld(100, 0);
        Assert.True(undo.Undo(doc));

        var restoredText = Assert.IsType<TextShape>(doc.Shapes[0]);
        var restoredPath = Assert.IsType<PathShape>(doc.Shapes[1]);
        Assert.Same(origTextPolys, restoredText.GetCachedWorldPolylines(restoredText.Transform, 0.05));
        Assert.Same(origPathPolys, restoredPath.GetCachedWorldPolylines(restoredPath.Transform, 0.05));
        Assert.Equal(0, restoredText.LocalOutlineBuildCount);

        // 4. DocumentEditorService.ComputeGridArray reuses flattened Skia glyphs across all grid cells
        var editor = new DocumentEditorService();
        var created = editor.ComputeGridArray(
            new ShapeItem[] { restoredText },
            editor.GetSelectionBounds(doc, new[] { restoredText.Id }),
            rows: 3,
            columns: 3,
            xGapMm: 5,
            yGapMm: 5);
        Assert.Equal(8, created.Count);
        foreach (var cell in created)
        {
            var cellText = Assert.IsType<TextShape>(cell);
            Assert.NotEmpty(cellText.GetCachedWorldPolylines(cellText.Transform, 0.05));
            Assert.False(cellText.GetWorldBounds(0.05).IsEmpty);
            Assert.Equal(0, cellText.LocalOutlineBuildCount);
        }
        Assert.Equal(1, text.LocalOutlineBuildCount);
        Assert.Equal(0, restoredText.LocalOutlineBuildCount);

        // 5. GroupShape.Ungroup preserves TextShape local outlines after baking group transform
        var groupedText = (TextShape)text.CloneWithNewIds();
        var group = new GroupShape
        {
            Transform = Matrix2D.CreateTranslation(20, 30),
            Children = new List<ShapeItem> { groupedText }
        };
        var ungrouped = group.Ungroup();
        var ungroupedText = Assert.IsType<TextShape>(Assert.Single(ungrouped));
        Assert.NotEmpty(ungroupedText.GetCachedWorldPolylines(ungroupedText.Transform, 0.05));
        Assert.Equal(0, ungroupedText.LocalOutlineBuildCount);
    }

    [Fact]
    public async Task ToolpathGenerator_ConcurrentClonedGenerationWithLiveMutations_PreservesGeometryWithoutExceptions()
    {
        var doc = LaserDocument.CreateDefault();
        var layerId = doc.Layers[0].Id;

        var line = new LineShape { LayerId = layerId, X1 = 0, Y1 = 0, X2 = 30, Y2 = 10 };
        var rect = new RectangleShape { LayerId = layerId, LocalWidth = 25, LocalHeight = 15, CornerRadius = 3, Transform = Matrix2D.CreateTranslation(40, 0) };
        var ellipse = new EllipseShape { LayerId = layerId, LocalWidth = 20, LocalHeight = 20, Transform = Matrix2D.CreateTranslation(80, 0) };
        var path = new PathShape
        {
            LayerId = layerId,
            Transform = Matrix2D.CreateTranslation(120, 0),
            SubPaths = new List<Polyline2D>
            {
                new(new[] { new Point2D(0, 0), new Point2D(15, 0), new Point2D(15, 15), new Point2D(0, 15) }, isClosed: true)
            }
        };
        var text = new TextShape
        {
            LayerId = layerId,
            Text = "BEAM",
            FontFamily = "Arial",
            FontSizeMm = 16,
            Transform = Matrix2D.CreateTranslation(10, 40)
        };
        var group = new GroupShape
        {
            LayerId = layerId,
            Transform = Matrix2D.CreateTranslation(0, 80),
            Children = new List<ShapeItem>
            {
                new RectangleShape { LayerId = layerId, LocalWidth = 12, LocalHeight = 12 },
                new TextShape { LayerId = layerId, Text = "OK", FontFamily = "Arial", FontSizeMm = 12, Transform = Matrix2D.CreateTranslation(20, 0) }
            }
        };

        doc.Shapes.AddRange(new ShapeItem[] { line, rect, ellipse, path, text, group });

        var profile = new MachineProfile { CurveToleranceMm = 0.05 };
        var generator = new ToolpathGenerator();
        var baseline = generator.Generate(doc, profile, TestContext.Current.CancellationToken);

        // Clone multiple snapshots before starting concurrent reads + live mutations
        var snapshots = Enumerable.Range(0, 8).Select(_ => doc.Clone()).ToArray();

        var workerTasks = snapshots.Select(snapshot => Task.Run(() =>
        {
            var localGenerator = new ToolpathGenerator();
            for (int iter = 0; iter < 5; iter++)
            {
                var job = localGenerator.Generate(snapshot, profile);
                Assert.Equal(baseline.Moves.Count, job.Moves.Count);
                Assert.Equal(baseline.Bounds, job.Bounds);
                Assert.Equal(baseline.TotalCutDistanceMm, job.TotalCutDistanceMm, 6);
            }
        })).ToArray();

        // Concurrently mutate and invalidate the live original document on the caller thread
        for (int i = 0; i < 40; i++)
        {
            line.X2 = 30 + i;
            rect.LocalWidth = 25 + (i % 10);
            rect.CornerRadius = i % 5;
            ellipse.LocalHeight = 20 + (i % 7);
            path.SubPaths.Add(new Polyline2D(new[] { new Point2D(0, 0), new Point2D(i + 1, 5) }, isClosed: false));
            text.Text = $"LIVE_{i}";
            text.FontSizeMm = 14 + (i % 6);
            group.Children[0].TranslateWorld(1, 0);
            foreach (var s in doc.Shapes)
            {
                s.InvalidateCache();
                _ = s.GetWorldBounds(0.05);
            }
        }

        await Task.WhenAll(workerTasks);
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

    [Fact]
    public void ToleranceCache_SetAndClone_OverwritesInPlaceAndIsolatesOverflowBetweenClones()
    {
        ToleranceCache<DummyCacheEntry> original = default;
        var primary1 = new DummyCacheEntry { Value = 1 };
        var primary2 = new DummyCacheEntry { Value = 2 };
        var overflow1 = new DummyCacheEntry { Value = 10 };
        var overflow2 = new DummyCacheEntry { Value = 20 };

        original.Set(0.05, primary1);
        Assert.True(original.TryGetValue(0.05, out var found));
        Assert.Same(primary1, found);

        // Overwriting primary slot at the same tolerance replaces it in place.
        original.Set(0.05, primary2);
        Assert.True(original.TryGetValue(0.05, out found));
        Assert.Same(primary2, found);

        // Adding a secondary tolerance populates overflow.
        original.Set(0.08, overflow1);

        // Cloning preserves both primary and overflow references while isolating future mutations.
        var clone = original.Clone();
        Assert.True(clone.TryGetValue(0.05, out var clonedPrimary));
        Assert.Same(primary2, clonedPrimary);
        Assert.True(clone.TryGetValue(0.08, out var clonedOverflow));
        Assert.Same(overflow1, clonedOverflow);

        // Mutating clone's overflow does not affect original.
        clone.Set(0.08, overflow2);
        Assert.True(clone.TryGetValue(0.08, out var updatedCloneOverflow));
        Assert.Same(overflow2, updatedCloneOverflow);
        Assert.True(original.TryGetValue(0.08, out var originalOverflowAfter));
        Assert.Same(overflow1, originalOverflowAfter);

        // Clearing original does not affect clone.
        original.Clear();
        Assert.False(original.TryGetValue(0.05, out _));
        Assert.False(original.TryGetValue(0.08, out _));
        Assert.True(clone.TryGetValue(0.05, out var clonePrimaryAfterClear));
        Assert.Same(primary2, clonePrimaryAfterClear);
        Assert.True(clone.TryGetValue(0.08, out var cloneOverflowAfterClear));
        Assert.Same(overflow2, cloneOverflowAfterClear);
    }
}
