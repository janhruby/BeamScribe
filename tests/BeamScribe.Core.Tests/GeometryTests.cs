using System;
using System.Collections.Generic;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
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
}
