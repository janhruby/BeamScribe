using System;
using System.Collections.Generic;
using System.Linq;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using Xunit;

namespace BeamScribe.Core.Tests;

public class OffsetGeometryTests
{
    [Fact]
    public void HasClosedGeometry_DetectsClosedAndOpenShapesAccurately()
    {
        var doc = LaserDocument.CreateDefault();
        Guid layerId = doc.Layers[0].Id;

        var line = new LineShape { LayerId = layerId, X1 = 0, Y1 = 0, X2 = 20, Y2 = 0 };
        var rect = new RectangleShape { LayerId = layerId, LocalWidth = 20, LocalHeight = 10 };
        var ellipse = new EllipseShape { LayerId = layerId, LocalWidth = 20, LocalHeight = 20 };
        var openPath = new PathShape
        {
            LayerId = layerId,
            SubPaths = new List<Polyline2D>
            {
                new(new[] { new Point2D(0, 0), new Point2D(10, 0), new Point2D(10, 10) }, isClosed: false)
            }
        };
        var closedPath = new PathShape
        {
            LayerId = layerId,
            SubPaths = new List<Polyline2D>
            {
                new(new[] { new Point2D(0, 0), new Point2D(10, 0), new Point2D(10, 10) }, isClosed: true)
            }
        };
        var text = new TextShape { LayerId = layerId, Text = "A", FontSizeMm = 12 };
        var openGroup = new GroupShape { LayerId = layerId, Children = new List<ShapeItem> { line, openPath } };
        var closedGroup = new GroupShape { LayerId = layerId, Children = new List<ShapeItem> { line, rect } };
        var hiddenRect = new RectangleShape { LayerId = layerId, LocalWidth = 10, LocalHeight = 10, IsVisible = false };

        doc.Shapes.AddRange(new ShapeItem[] { line, rect, ellipse, openPath, closedPath, text, openGroup, closedGroup, hiddenRect });

        Assert.False(DocumentEditor.HasClosedGeometry(doc, Array.Empty<Guid>()));
        Assert.False(DocumentEditor.HasClosedGeometry(doc, new[] { line.Id }));
        Assert.False(DocumentEditor.HasClosedGeometry(doc, new[] { openPath.Id }));
        Assert.False(DocumentEditor.HasClosedGeometry(doc, new[] { openGroup.Id }));
        Assert.False(DocumentEditor.HasClosedGeometry(doc, new[] { hiddenRect.Id }));
        Assert.False(DocumentEditor.HasClosedGeometry(doc, new[] { line.Id, openPath.Id }));

        Assert.True(DocumentEditor.HasClosedGeometry(doc, new[] { rect.Id }));
        Assert.True(DocumentEditor.HasClosedGeometry(doc, new[] { ellipse.Id }));
        Assert.True(DocumentEditor.HasClosedGeometry(doc, new[] { closedPath.Id }));
        Assert.True(DocumentEditor.HasClosedGeometry(doc, new[] { text.Id }));
        Assert.True(DocumentEditor.HasClosedGeometry(doc, new[] { closedGroup.Id }));
        Assert.True(DocumentEditor.HasClosedGeometry(doc, new[] { line.Id, rect.Id }));
    }

    private static List<ShapeItem> ApplyOffsetToDocument(
        LaserDocument doc,
        IReadOnlyCollection<Guid> selectedIds,
        double offsetMm,
        UndoRedoManager undo,
        OffsetCornerStyle cornerStyle = OffsetCornerStyle.Round)
    {
        var selected = DocumentEditor.GetSelectedShapes(doc, selectedIds);
        var validLayerIds = new HashSet<Guid>(doc.Layers.Select(l => l.Id));
        Guid defaultLayerId = doc.Layers.Count > 0 ? doc.Layers[0].Id : Guid.Empty;
        var created = DocumentEditor.ComputeOffsetShapes(selected, validLayerIds, defaultLayerId, offsetMm, cornerStyle);
        if (created.Count == 0) return created;

        undo.PushCheckpoint("Offset", doc);
        doc.Shapes.AddRange(created);
        return created;
    }

    [Fact]
    public void OffsetShapes_PositiveOffset_InflatesRectangleAndPreservesOriginal()
    {
        var doc = LaserDocument.CreateDefault();
        var undo = new UndoRedoManager();
        var layer = DocumentEditor.AddLayer(doc, undo);

        var rect = new RectangleShape
        {
            Name = "Box",
            LayerId = layer.Id,
            LocalWidth = 20,
            LocalHeight = 10,
            Transform = Matrix2D.CreateTranslation(10, 15)
        };
        doc.Shapes.Add(rect);

        var created = ApplyOffsetToDocument(doc, new[] { rect.Id }, offsetMm: 2.5, undo);

        var offsetPath = Assert.IsType<PathShape>(Assert.Single(created));
        Assert.Equal(2, doc.Shapes.Count);
        Assert.Same(rect, doc.Shapes[0]);
        Assert.Same(offsetPath, doc.Shapes[1]);
        Assert.Equal(layer.Id, offsetPath.LayerId);
        Assert.Equal("Box (Offset)", offsetPath.Name);
        Assert.All(offsetPath.SubPaths, sp => Assert.True(sp.IsClosed));

        var bounds = offsetPath.GetWorldBounds();
        Assert.Equal(7.5, bounds.MinX, 2);
        Assert.Equal(12.5, bounds.MinY, 2);
        Assert.Equal(32.5, bounds.MaxX, 2);
        Assert.Equal(27.5, bounds.MaxY, 2);
    }

    [Fact]
    public void OffsetShapes_NegativeOffset_DeflatesRectangle()
    {
        var doc = LaserDocument.CreateDefault();
        Guid layerId = doc.Layers[0].Id;
        var rect = new RectangleShape
        {
            Name = "Box",
            LayerId = layerId,
            LocalWidth = 20,
            LocalHeight = 12,
            Transform = Matrix2D.CreateTranslation(10, 10)
        };
        var validLayerIds = new HashSet<Guid> { layerId };

        var created = DocumentEditor.ComputeOffsetShapes(new ShapeItem[] { rect }, validLayerIds, layerId, offsetMm: -2.0);

        var offsetPath = Assert.IsType<PathShape>(Assert.Single(created));
        var bounds = offsetPath.GetWorldBounds();
        Assert.Equal(12.0, bounds.MinX, 2);
        Assert.Equal(12.0, bounds.MinY, 2);
        Assert.Equal(28.0, bounds.MaxX, 2);
        Assert.Equal(20.0, bounds.MaxY, 2);
    }

    [Fact]
    public void OffsetShapes_EllipseAndRotatedFlippedRectangle_InflateAndDeflateCorrectly()
    {
        var doc = LaserDocument.CreateDefault();
        Guid layerId = doc.Layers[0].Id;
        var validLayerIds = new HashSet<Guid> { layerId };

        var ellipse = new EllipseShape
        {
            Name = "Circle",
            LayerId = layerId,
            LocalWidth = 40,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(10, 10)
        };
        var flippedRotatedRect = new RectangleShape
        {
            Name = "FlippedRect",
            LayerId = layerId,
            LocalWidth = 20,
            LocalHeight = 10,
            Transform = Matrix2D.Multiply(
                Matrix2D.CreateRotationDegrees(45, 50, 50),
                Matrix2D.Multiply(Matrix2D.CreateScale(-1, 1, 50, 50), Matrix2D.CreateTranslation(40, 45)))
        };

        var inflatedEllipse = Assert.IsType<PathShape>(
            Assert.Single(DocumentEditor.ComputeOffsetShapes(new ShapeItem[] { ellipse }, validLayerIds, layerId, offsetMm: 3.0)));
        var eb = inflatedEllipse.GetWorldBounds();
        Assert.Equal(46.0, eb.Width, tolerance: 0.15);
        Assert.Equal(26.0, eb.Height, tolerance: 0.15);
        Assert.Equal(7.0, eb.MinX, tolerance: 0.1);
        Assert.Equal(7.0, eb.MinY, tolerance: 0.1);

        var origRectBounds = flippedRotatedRect.GetWorldBounds();
        var deflatedRect = Assert.IsType<PathShape>(
            Assert.Single(DocumentEditor.ComputeOffsetShapes(new ShapeItem[] { flippedRotatedRect }, validLayerIds, layerId, offsetMm: -1.5)));
        var rb = deflatedRect.GetWorldBounds();
        Assert.True(rb.Width < origRectBounds.Width - 2.0);
        Assert.True(rb.Height < origRectBounds.Height - 2.0);
        Assert.Equal(origRectBounds.Center.X, rb.Center.X, 1);
        Assert.Equal(origRectBounds.Center.Y, rb.Center.Y, 1);
    }

    [Fact]
    public void OffsetShapes_HollowShape_InflatesOuterAndShrinksHole_AndViceVersa()
    {
        var doc = LaserDocument.CreateDefault();
        Guid layerId = doc.Layers[0].Id;
        var validLayerIds = new HashSet<Guid> { layerId };
        var outer = new Polyline2D(new[]
        {
            new Point2D(0, 0), new Point2D(30, 0), new Point2D(30, 30), new Point2D(0, 30)
        }, isClosed: true);
        var hole = new Polyline2D(new[]
        {
            new Point2D(10, 10), new Point2D(20, 10), new Point2D(20, 20), new Point2D(10, 20)
        }, isClosed: true);

        // Intentionally use same winding for both rings to verify EvenOdd normalization
        var hollow = new PathShape
        {
            Name = "Frame",
            LayerId = layerId,
            SubPaths = new List<Polyline2D> { outer, hole }
        };

        var positive = Assert.IsType<PathShape>(
            Assert.Single(DocumentEditor.ComputeOffsetShapes(new ShapeItem[] { hollow }, validLayerIds, layerId, offsetMm: 1.5)));
        Assert.Equal(2, positive.SubPaths.Count);
        var posOrdered = positive.SubPaths.OrderBy(p => p.GetBounds().Width).ToList();
        Assert.Equal(7.0, posOrdered[0].GetBounds().Width, 2);
        Assert.Equal(33.0, posOrdered[1].GetBounds().Width, 2);

        var negative = Assert.IsType<PathShape>(
            Assert.Single(DocumentEditor.ComputeOffsetShapes(new ShapeItem[] { hollow }, validLayerIds, layerId, offsetMm: -1.5)));
        Assert.Equal(2, negative.SubPaths.Count);
        var negOrdered = negative.SubPaths.OrderBy(p => p.GetBounds().Width).ToList();
        Assert.Equal(13.0, negOrdered[0].GetBounds().Width, 2);
        Assert.Equal(27.0, negOrdered[1].GetBounds().Width, 2);
    }

    [Fact]
    public void OffsetShapes_CornerStyles_ProduceExpectedGeometry()
    {
        var doc = LaserDocument.CreateDefault();
        Guid layerId = doc.Layers[0].Id;
        var validLayerIds = new HashSet<Guid> { layerId };
        var rect = new RectangleShape
        {
            LayerId = layerId,
            LocalWidth = 20,
            LocalHeight = 20
        };
        var selected = new ShapeItem[] { rect };

        var miter = Assert.IsType<PathShape>(
            Assert.Single(DocumentEditor.ComputeOffsetShapes(selected, validLayerIds, layerId, 2.0, OffsetCornerStyle.Miter)));
        var bevel = Assert.IsType<PathShape>(
            Assert.Single(DocumentEditor.ComputeOffsetShapes(selected, validLayerIds, layerId, 2.0, OffsetCornerStyle.Bevel)));
        var round = Assert.IsType<PathShape>(
            Assert.Single(DocumentEditor.ComputeOffsetShapes(selected, validLayerIds, layerId, 2.0, OffsetCornerStyle.Round)));

        Assert.Equal(4, Assert.Single(miter.SubPaths).Points.Count);
        Assert.Equal(8, Assert.Single(bevel.SubPaths).Points.Count);
        Assert.True(Assert.Single(round.SubPaths).Points.Count > 8);

        foreach (var path in new[] { miter, bevel, round })
        {
            var b = path.GetWorldBounds();
            Assert.Equal(-2.0, b.MinX, 2);
            Assert.Equal(-2.0, b.MinY, 2);
            Assert.Equal(24.0, b.Width, 2);
            Assert.Equal(24.0, b.Height, 2);
        }
    }

    [Fact]
    public void OffsetShapes_OverDeflation_DoesNotMutateDocumentOrPushUndoCheckpoint()
    {
        var doc = LaserDocument.CreateDefault();
        var undo = new UndoRedoManager();
        Guid layerId = doc.Layers[0].Id;
        var rect = new RectangleShape { LayerId = layerId, LocalWidth = 20, LocalHeight = 20 };
        doc.Shapes.Add(rect);

        var created = DocumentEditor.ComputeOffsetShapes(
            new ShapeItem[] { rect },
            new HashSet<Guid> { layerId },
            layerId,
            offsetMm: -15.0);

        Assert.Empty(created);
        Assert.Single(doc.Shapes);
        Assert.False(undo.CanUndo);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.00001)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(DocumentEditor.MaxOffsetMm + 1.0)]
    [InlineData(-(DocumentEditor.MaxOffsetMm + 1.0))]
    public void OffsetShapes_InvalidOffsets_ReturnEmptyWithoutMutatingOrCheckpointing(double offsetMm)
    {
        var doc = LaserDocument.CreateDefault();
        var undo = new UndoRedoManager();
        Guid layerId = doc.Layers[0].Id;
        var rect = new RectangleShape { LayerId = layerId, LocalWidth = 20, LocalHeight = 20 };
        doc.Shapes.Add(rect);

        var created = DocumentEditor.ComputeOffsetShapes(
            new ShapeItem[] { rect },
            new HashSet<Guid> { layerId },
            layerId,
            offsetMm);

        Assert.Empty(created);
        Assert.Single(doc.Shapes);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void OffsetShapes_RespectsUndoRedoTimeline()
    {
        var doc = LaserDocument.CreateDefault();
        var undo = new UndoRedoManager();
        var rect = new RectangleShape { Name = "Base", LayerId = doc.Layers[0].Id, LocalWidth = 20, LocalHeight = 20 };
        doc.Shapes.Add(rect);

        var first = Assert.Single(ApplyOffsetToDocument(doc, new[] { rect.Id }, 2.0, undo));
        var second = Assert.Single(ApplyOffsetToDocument(doc, new[] { first.Id }, -1.0, undo));
        Assert.Equal(3, doc.Shapes.Count);
        Assert.Equal(22.0, second.GetWorldBounds().Width, 2);

        Assert.True(undo.Undo(doc));
        Assert.Equal(2, doc.Shapes.Count);
        Assert.Equal(24.0, doc.Shapes[1].GetWorldBounds().Width, 2);

        Assert.True(undo.Undo(doc));
        Assert.Single(doc.Shapes);
        Assert.Equal(rect.Id, doc.Shapes[0].Id);
        Assert.False(undo.CanUndo);

        Assert.True(undo.Redo(doc));
        Assert.Equal(2, doc.Shapes.Count);
        Assert.Equal(first.Id, doc.Shapes[1].Id);

        Assert.True(undo.Redo(doc));
        Assert.Equal(3, doc.Shapes.Count);
        Assert.Equal(second.Id, doc.Shapes[2].Id);
        Assert.False(undo.CanRedo);
    }

    [Fact]
    public void ComputeOffsetShapes_ResolvesNestedGroupLayerFromVisibleChildrenWithoutMutatingDocument()
    {
        var doc = LaserDocument.CreateDefault();
        var undo = new UndoRedoManager();
        var hiddenLayer = DocumentEditor.AddLayer(doc, undo);
        var visibleLayer = DocumentEditor.AddLayer(doc, undo);
        undo.Clear();

        var hiddenChild = new RectangleShape
        {
            Name = "Hidden",
            LayerId = hiddenLayer.Id,
            IsVisible = false,
            LocalWidth = 10,
            LocalHeight = 10
        };
        var nestedVisibleChild = new RectangleShape
        {
            Name = "Visible",
            LayerId = visibleLayer.Id,
            IsVisible = true,
            LocalWidth = 20,
            LocalHeight = 20
        };
        var innerGroup = new GroupShape
        {
            Name = "Inner",
            LayerId = Guid.Empty,
            Children = new List<ShapeItem> { nestedVisibleChild }
        };
        var outerGroup = new GroupShape
        {
            Name = "Outer",
            LayerId = Guid.Empty,
            Children = new List<ShapeItem> { hiddenChild, innerGroup }
        };
        doc.Shapes.Add(outerGroup);

        var validLayerIds = new HashSet<Guid>(doc.Layers.Select(l => l.Id));
        var cloned = new List<ShapeItem> { outerGroup.CloneWithNewIds(preserveIds: true) };

        var created = DocumentEditor.ComputeOffsetShapes(
            cloned,
            validLayerIds,
            doc.Layers[0].Id,
            offsetMm: 2.0,
            OffsetCornerStyle.Miter);

        var offsetPath = Assert.IsType<PathShape>(Assert.Single(created));
        Assert.Equal(visibleLayer.Id, offsetPath.LayerId);
        Assert.Equal("Outer (Offset)", offsetPath.Name);
        Assert.Equal(24.0, offsetPath.GetWorldBounds().Width, 2);
        // Pure compute must not mutate Document or UndoRedoManager
        Assert.Single(doc.Shapes);
        Assert.False(undo.CanUndo);
    }
}
