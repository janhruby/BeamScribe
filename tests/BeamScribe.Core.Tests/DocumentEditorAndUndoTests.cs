using System;
using System.Collections.Generic;
using System.Linq;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using Xunit;

namespace BeamScribe.Core.Tests;

public class DocumentEditorAndUndoTests
{
    [Fact]
    public void UndoRedoManager_UndoRedoAndClear_WorkAsExpected()
    {
        var doc = LaserDocument.CreateDefault();
        var undo = new UndoRedoManager();
        var layerId = doc.Layers[0].Id;

        undo.PushCheckpoint("Add Rect", doc);
        doc.Shapes.Add(new RectangleShape { LayerId = layerId, LocalWidth = 20, LocalHeight = 10 });
        Assert.True(undo.CanUndo);
        Assert.False(undo.CanRedo);

        Assert.True(undo.Undo(doc));
        Assert.Empty(doc.Shapes);
        Assert.True(undo.CanRedo);

        Assert.True(undo.Redo(doc));
        Assert.Single(doc.Shapes);

        undo.Clear();
        Assert.False(undo.CanUndo);
        Assert.False(undo.CanRedo);
    }

    [Fact]
    public void DocumentEditor_AlignShapes_AlignsAllSixModesCorrectly()
    {
        var doc = LaserDocument.CreateDefault();
        var undo = new UndoRedoManager();
        var layerId = doc.Layers[0].Id;

        var r1 = new RectangleShape { LayerId = layerId, LocalWidth = 20, LocalHeight = 10, Transform = Matrix2D.CreateTranslation(10, 10) };
        var r2 = new RectangleShape { LayerId = layerId, LocalWidth = 40, LocalHeight = 30, Transform = Matrix2D.CreateTranslation(60, 50) };
        doc.Shapes.Add(r1);
        doc.Shapes.Add(r2);
        var ids = new[] { r1.Id, r2.Id };

        DocumentEditor.AlignShapes(doc, ids, AlignMode.Left, undo);
        Assert.Equal(10, r2.GetWorldBounds().MinX, 3);

        DocumentEditor.AlignShapes(doc, ids, AlignMode.Right, undo);
        Assert.Equal(50, r1.GetWorldBounds().MaxX, 3);

        DocumentEditor.AlignShapes(doc, ids, AlignMode.CenterX, undo);
        Assert.Equal(r1.GetWorldBounds().Center.X, r2.GetWorldBounds().Center.X, 3);

        DocumentEditor.AlignShapes(doc, ids, AlignMode.Bottom, undo);
        Assert.Equal(10, r2.GetWorldBounds().MinY, 3);

        DocumentEditor.AlignShapes(doc, ids, AlignMode.Top, undo);
        Assert.Equal(40, r1.GetWorldBounds().MaxY, 3);

        DocumentEditor.AlignShapes(doc, ids, AlignMode.CenterY, undo);
        Assert.Equal(r1.GetWorldBounds().Center.Y, r2.GetWorldBounds().Center.Y, 3);
    }

    [Fact]
    public void DocumentEditor_GroupUngroupAndDeleteLayer_UpdatesNestedShapes()
    {
        var doc = LaserDocument.CreateDefault();
        var undo = new UndoRedoManager();
        var layer0 = doc.Layers[0];
        var layer1 = doc.Layers[1];

        var a = new RectangleShape { LayerId = layer1.Id, LocalWidth = 10, LocalHeight = 10 };
        var b = new EllipseShape { LayerId = layer1.Id, LocalWidth = 10, LocalHeight = 10, Transform = Matrix2D.CreateTranslation(20, 0) };
        doc.Shapes.Add(a);
        doc.Shapes.Add(b);

        var group = DocumentEditor.GroupShapes(doc, new[] { a.Id, b.Id }, undo);
        Assert.NotNull(group);
        Assert.Single(doc.Shapes);

        var fallback = DocumentEditor.DeleteLayer(doc, layer1, undo);
        Assert.NotNull(fallback);
        Assert.All(group!.Children, c => Assert.Equal(fallback!.Id, c.LayerId));

        var ungrouped = DocumentEditor.UngroupShapes(doc, new[] { group.Id }, undo);
        Assert.Equal(2, ungrouped.Count);
        Assert.Equal(2, doc.Shapes.Count);
    }

    [Fact]
    public void DocumentEditor_GridArrayCenterFlipAndTransform_ProduceExpectedBounds()
    {
        var doc = LaserDocument.CreateDefault();
        var undo = new UndoRedoManager();
        var machine = new MachineProfile { WorkAreaWidthMm = 400, WorkAreaHeightMm = 400 };
        var rect = new RectangleShape { LayerId = doc.Layers[0].Id, LocalWidth = 20, LocalHeight = 10, CornerRadius = 2 };
        doc.Shapes.Add(rect);

        DocumentEditor.ApplyNumericTransform(doc, new[] { rect.Id }, AnchorPoint.BottomLeft, 50, 60, 40, 20, undo);
        var b = rect.GetWorldBounds();
        Assert.Equal(50, b.MinX, 2);
        Assert.Equal(60, b.MinY, 2);
        Assert.Equal(40, b.Width, 2);
        Assert.Equal(20, b.Height, 2);
        Assert.Equal(2, rect.CornerRadius, 2);

        DocumentEditor.CenterOnBed(doc, new[] { rect.Id }, machine, undo);
        Assert.Equal(200, rect.GetWorldBounds().Center.X, 2);
        Assert.Equal(200, rect.GetWorldBounds().Center.Y, 2);

        var copies = DocumentEditor.CreateGridArray(doc, new[] { rect.Id }, rows: 2, columns: 3, xGapMm: 5, yGapMm: 5, undo);
        Assert.Equal(5, copies.Count);
        Assert.Equal(6, doc.Shapes.Count);
    }
}
