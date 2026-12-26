using System;
using System.Collections.Generic;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;
using SkiaSharp;
using Xunit;

namespace BeamScribe.Core.Tests;

public class GeometryTests
{
    [Fact]
    public void Matrix2D_MultiplyAndInvert_RoundTripsPoint()
    {
        var t = Matrix2D.CreateTranslation(25, -10);
        var r = Matrix2D.CreateRotationDegrees(37.5, 50, 50);
        var s = Matrix2D.CreateScale(1.5, 0.75);
        var m = Matrix2D.Multiply(t, Matrix2D.Multiply(r, s));

        Assert.True(m.TryInvert(out var inv));
        var p = new Point2D(12.34, 56.78);
        var roundTrip = inv.TransformPoint(m.TransformPoint(p));

        Assert.InRange(roundTrip.X, p.X - 1e-6, p.X + 1e-6);
        Assert.InRange(roundTrip.Y, p.Y - 1e-6, p.Y + 1e-6);
    }

    [Fact]
    public void RectangleShape_ScaleAroundAnchor_PreservesCornerRadius()
    {
        var rect = new RectangleShape
        {
            LocalWidth = 40,
            LocalHeight = 20,
            CornerRadius = 4,
            Transform = Matrix2D.CreateTranslation(10, 10)
        };

        rect.ScaleAroundAnchor(AnchorPoint.BottomLeft, 80, 50);

        Assert.Equal(80, rect.LocalWidth, 3);
        Assert.Equal(50, rect.LocalHeight, 3);
        Assert.Equal(4, rect.CornerRadius, 3);

        var bounds = rect.GetWorldBounds();
        Assert.Equal(10, bounds.MinX, 2);
        Assert.Equal(10, bounds.MinY, 2);
        Assert.Equal(80, bounds.Width, 2);
        Assert.Equal(50, bounds.Height, 2);
    }

    [Fact]
    public void RectangleShape_ScaleAroundAnchor_ClampsCornerRadiusWhenShrunk()
    {
        var rect = new RectangleShape
        {
            LocalWidth = 40,
            LocalHeight = 20,
            CornerRadius = 8,
            Transform = Matrix2D.CreateTranslation(10, 10)
        };

        rect.ScaleAroundAnchor(AnchorPoint.BottomLeft, 10, 6);

        Assert.Equal(10, rect.LocalWidth, 3);
        Assert.Equal(6, rect.LocalHeight, 3);
        Assert.Equal(3, rect.CornerRadius, 3);

        var bounds = rect.GetWorldBounds();
        Assert.Equal(10, bounds.MinX, 2);
        Assert.Equal(10, bounds.MinY, 2);
        Assert.Equal(10, bounds.Width, 2);
        Assert.Equal(6, bounds.Height, 2);
    }

    [Fact]
    public void EllipseShape_ScaleAroundAnchor_AxisAlignedAndFlipped_UpdatesLocalDimensionsAndPreservesFlip()
    {
        var ellipse = new EllipseShape
        {
            LocalWidth = 40,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(10, 15)
        };

        ellipse.ScaleAroundAnchor(AnchorPoint.Center, 80, 50);

        Assert.Equal(80, ellipse.LocalWidth, 3);
        Assert.Equal(50, ellipse.LocalHeight, 3);
        var bounds = ellipse.GetWorldBounds();
        Assert.Equal(30, bounds.Center.X, 1);
        Assert.Equal(25, bounds.Center.Y, 1);
        Assert.Equal(80, bounds.Width, 1);
        Assert.Equal(50, bounds.Height, 1);

        // Flipped vertically (negative determinant -> sy < 0)
        ellipse.FlipVertical(bounds.Center.Y);
        var flippedBoundsBefore = ellipse.GetWorldBounds();

        ellipse.ScaleAroundAnchor(AnchorPoint.TopRight, 60, 30);

        Assert.Equal(60, ellipse.LocalWidth, 3);
        Assert.Equal(30, ellipse.LocalHeight, 3);
        var (sx, sy) = ellipse.Transform.GetScaleFactors();
        Assert.Equal(1, sx, 3);
        Assert.Equal(-1, sy, 3);
        var flippedBoundsAfter = ellipse.GetWorldBounds();
        Assert.Equal(flippedBoundsBefore.MaxX, flippedBoundsAfter.MaxX, 1);
        Assert.Equal(flippedBoundsBefore.MaxY, flippedBoundsAfter.MaxY, 1);
        Assert.Equal(60, flippedBoundsAfter.Width, 1);
        Assert.Equal(30, flippedBoundsAfter.Height, 1);
    }

    [Fact]
    public void EllipseShape_ScaleAroundAnchor_WhenRotated_FallsBackToTransformScaling()
    {
        var ellipse = new EllipseShape
        {
            LocalWidth = 40,
            LocalHeight = 20,
            Transform = Matrix2D.Multiply(
                Matrix2D.CreateTranslation(20, 20),
                Matrix2D.CreateRotationDegrees(30))
        };

        var beforeBounds = ellipse.GetWorldBounds();
        ellipse.ScaleAroundAnchor(AnchorPoint.BottomLeft, beforeBounds.Width * 2, beforeBounds.Height * 1.5);

        // Local dimensions remain unchanged when using rotated base.ScaleAroundAnchor fallback
        Assert.Equal(40, ellipse.LocalWidth, 3);
        Assert.Equal(20, ellipse.LocalHeight, 3);
        var afterBounds = ellipse.GetWorldBounds();
        Assert.Equal(beforeBounds.MinX, afterBounds.MinX, 1);
        Assert.Equal(beforeBounds.MinY, afterBounds.MinY, 1);
        Assert.Equal(beforeBounds.Width * 2, afterBounds.Width, 1);
        Assert.Equal(beforeBounds.Height * 1.5, afterBounds.Height, 1);
    }

    [Fact]
    public void SizedShape_ResizeAxisAligned_UpdatesDimensionsClampsMinAndCornerRadius()
    {
        var rectOrig = Matrix2D.CreateTranslation(10, 20);
        var rect = new RectangleShape
        {
            LocalWidth = 40,
            LocalHeight = 20,
            CornerRadius = 8,
            Transform = rectOrig
        };
        var shrinkMat = Matrix2D.CreateScale(0.25, 0.25, 10, 20);

        rect.ResizeAxisAligned(10, 5, rectOrig, shrinkMat);

        Assert.Equal(10, rect.LocalWidth, 3);
        Assert.Equal(5, rect.LocalHeight, 3);
        Assert.Equal(2.5, rect.CornerRadius, 3);
        Assert.Equal(10, rect.Transform.Tx, 3);
        Assert.Equal(20, rect.Transform.Ty, 3);

        // Minimum dimension clamp (0.1) for ResizeAxisAligned
        var ellipseOrig = Matrix2D.CreateTranslation(5, 15);
        var ellipse = new EllipseShape
        {
            LocalWidth = 20,
            LocalHeight = 20,
            Transform = ellipseOrig
        };
        ellipse.ResizeAxisAligned(0.01, 0.02, ellipseOrig, Matrix2D.Identity);

        Assert.Equal(0.1, ellipse.LocalWidth, 3);
        Assert.Equal(0.1, ellipse.LocalHeight, 3);
        Assert.Equal(5, ellipse.Transform.Tx, 3);
        Assert.Equal(15, ellipse.Transform.Ty, 3);
    }

    [Fact]
    public void GroupShape_Ungroup_PreservesWorldCoordinates()
    {
        var child = new RectangleShape
        {
            LocalWidth = 20,
            LocalHeight = 10,
            Transform = Matrix2D.CreateTranslation(5, 5)
        };

        var group = new GroupShape
        {
            Transform = Matrix2D.Multiply(
                Matrix2D.CreateTranslation(30, 40),
                Matrix2D.CreateRotationDegrees(90)),
            Children = new List<ShapeItem> { child }
        };

        var groupedBounds = group.GetWorldBounds();
        var ungrouped = group.Ungroup();

        Assert.Single(ungrouped);
        var ungroupedBounds = ungrouped[0].GetWorldBounds();
        Assert.Equal(groupedBounds.MinX, ungroupedBounds.MinX, 3);
        Assert.Equal(groupedBounds.MinY, ungroupedBounds.MinY, 3);
        Assert.Equal(groupedBounds.Width, ungroupedBounds.Width, 3);
        Assert.Equal(groupedBounds.Height, ungroupedBounds.Height, 3);
    }

    [Fact]
    public void TextShape_ProducesUprightNonEmptyContours()
    {
        var text = new TextShape
        {
            Text = "LASER",
            FontFamily = "Arial",
            FontSizeMm = 20,
            Transform = Matrix2D.CreateTranslation(15, 25)
        };

        var polys = text.GetWorldPolylines(0.05);
        Assert.NotEmpty(polys);

        var bounds = text.GetWorldBounds();
        Assert.Equal(15, bounds.MinX, 1);
        Assert.Equal(25, bounds.MinY, 1);
        Assert.True(bounds.Height > 10 && bounds.Height < 30);
        Assert.True(bounds.Width > 30);

        // Changing text must invalidate cache and update geometry
        text.Text = "A";
        var singleBounds = text.GetWorldBounds();
        Assert.True(singleBounds.Width < bounds.Width * 0.5);
    }

    [Fact]
    public void AutoJoinOpenPolylines_JoinsFourSegmentsIntoClosedRect()
    {
        var segments = new List<Polyline2D>
        {
            new(new[] { new Point2D(0, 0), new Point2D(50, 0) }, false),
            new(new[] { new Point2D(50, 30), new Point2D(50, 0.002) }, false), // reversed & slight gap
            new(new[] { new Point2D(50, 30), new Point2D(0, 30) }, false),
            new(new[] { new Point2D(0, 0), new Point2D(0, 30) }, false)
        };

        var joined = PathFlattener.AutoJoinOpenPolylines(segments, toleranceMm: 0.01);

        Assert.Single(joined);
        Assert.True(joined[0].IsClosed);
        Assert.Equal(4, joined[0].Points.Count);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(-10.0)]
    [InlineData(1_000_000.0)]
    public void TextShape_GetLocalPolylines_HandlesOutOfRangeAndNonFiniteFontSizeSafely(double fontSizeMm)
    {
        var text = new TextShape
        {
            Text = "A",
            FontFamily = "Arial",
            FontSizeMm = fontSizeMm
        };

        var polys = text.GetLocalPolylines(0.05);
        Assert.NotEmpty(polys);
        foreach (var poly in polys)
        {
            foreach (var pt in poly.Points)
            {
                Assert.True(double.IsFinite(pt.X));
                Assert.True(double.IsFinite(pt.Y));
            }
        }
    }

    [Fact]
    public void PathFlattener_FlattenSKPath_EnforcesVertexBudget()
    {
        var builder = new SKPathBuilder();
        builder.AddCircle(0, 0, 500);
        using var path = builder.Detach();

        var ex = Assert.Throws<ToolpathLimitExceededException>(() =>
            PathFlattener.FlattenSKPath(path, toleranceMm: 0.01, maxVertices: 25));
        Assert.Equal(nameof(ToolpathLimits.MaxFlattenedVertices), ex.LimitName);
    }

    [Fact]
    public void Matrix2D_TransformBounds_TransformsEmptyIdentityTranslateScaleAndRotate()
    {
        var rect = new Rect2D(10, 20, 30, 10);

        Assert.True(Matrix2D.CreateTranslation(5, 5).TransformBounds(Rect2D.Empty).IsEmpty);
        Assert.Equal(rect, Matrix2D.Identity.TransformBounds(rect));

        var translated = Matrix2D.CreateTranslation(15, -5).TransformBounds(rect);
        Assert.Equal(25, translated.MinX, 6);
        Assert.Equal(15, translated.MinY, 6);
        Assert.Equal(30, translated.Width, 6);
        Assert.Equal(10, translated.Height, 6);

        var scaled = Matrix2D.CreateScale(2.0, 3.0, 10, 20).TransformBounds(rect);
        Assert.Equal(10, scaled.MinX, 6);
        Assert.Equal(20, scaled.MinY, 6);
        Assert.Equal(60, scaled.Width, 6);
        Assert.Equal(30, scaled.Height, 6);

        var rotated = Matrix2D.CreateRotationDegrees(90, rect.Center.X, rect.Center.Y).TransformBounds(rect);
        Assert.Equal(rect.Center.X, rotated.Center.X, 6);
        Assert.Equal(rect.Center.Y, rotated.Center.Y, 6);
        Assert.Equal(10, rotated.Width, 6);
        Assert.Equal(30, rotated.Height, 6);
    }
}
