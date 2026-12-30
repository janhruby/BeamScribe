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
        var layer1 = DocumentEditor.AddLayer(doc, undo);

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

        var selected = DocumentEditor.GetSelectedShapes(doc, new[] { rect.Id });
        var bounds = DocumentEditor.GetSelectionBounds(doc, new[] { rect.Id });
        var copies = DocumentEditor.ComputeGridArray(selected, bounds, rows: 2, columns: 3, xGapMm: 5, yGapMm: 5);
        doc.Shapes.AddRange(copies);
        Assert.Equal(5, copies.Count);
        Assert.Equal(6, doc.Shapes.Count);
    }

    [Fact]
    public void UndoRedoManager_PreservesSnapshotIsolationWhileSharingImmutablePolylineBuffers()
    {
        var doc = LaserDocument.CreateDefault();
        var undo = new UndoRedoManager();
        var layerId = doc.Layers[0].Id;

        var originalPolyline = new Polyline2D(
            new[] { new Point2D(0, 0), new Point2D(20, 0), new Point2D(20, 10) },
            isClosed: true);
        var path = new PathShape
        {
            LayerId = layerId,
            SubPaths = new List<Polyline2D> { originalPolyline }
        };
        doc.Shapes.Add(path);

        DocumentEditor.NudgeShapes(doc, new[] { path.Id }, 10, 5, undo);
        DocumentEditor.NudgeShapes(doc, new[] { path.Id }, 15, 0, undo);

        Assert.True(undo.Undo(doc));
        var afterFirstUndo = Assert.IsType<PathShape>(doc.Shapes[0]);
        Assert.Equal(10, afterFirstUndo.Transform.Tx, 6);
        Assert.Equal(5, afterFirstUndo.Transform.Ty, 6);
        Assert.Same(originalPolyline, afterFirstUndo.SubPaths[0]);
        Assert.Same(originalPolyline.Points, afterFirstUndo.SubPaths[0].Points);

        // Mutate the restored shape's transform and SubPaths list without pushing a checkpoint
        afterFirstUndo.TranslateWorld(100, 200);
        afterFirstUndo.SubPaths.Add(new Polyline2D(new[] { new Point2D(1, 1), new Point2D(2, 2) }, isClosed: false));

        // Redo snapshot must remain completely isolated from post-undo edits
        Assert.True(undo.Redo(doc));
        var afterRedo = Assert.IsType<PathShape>(doc.Shapes[0]);
        Assert.Equal(25, afterRedo.Transform.Tx, 6);
        Assert.Equal(5, afterRedo.Transform.Ty, 6);
        Assert.Single(afterRedo.SubPaths);
        Assert.Same(originalPolyline, afterRedo.SubPaths[0]);

        // Remaining older undo snapshot must also remain isolated
        Assert.True(undo.Undo(doc));
        Assert.True(undo.Undo(doc));
        var afterSecondUndo = Assert.IsType<PathShape>(doc.Shapes[0]);
        Assert.Equal(0, afterSecondUndo.Transform.Tx, 6);
        Assert.Equal(0, afterSecondUndo.Transform.Ty, 6);
        Assert.Single(afterSecondUndo.SubPaths);
        Assert.Same(originalPolyline, afterSecondUndo.SubPaths[0]);
    }

    [Fact]
    public void UndoRedoManager_HistoryCapEviction_RetainsNewest100Checkpoints()
    {
        var doc = LaserDocument.CreateDefault();
        var undo = new UndoRedoManager();
        var rect = new RectangleShape { LayerId = doc.Layers[0].Id, LocalWidth = 10, LocalHeight = 10 };
        doc.Shapes.Add(rect);

        const int totalEdits = 120;
        for (int i = 0; i < totalEdits; i++)
        {
            DocumentEditor.NudgeShapes(doc, new[] { rect.Id }, 1.0, 0.0, undo);
        }

        Assert.Equal(totalEdits, doc.Shapes[0].Transform.Tx, 6);

        int undoCount = 0;
        while (undo.Undo(doc))
        {
            undoCount++;
            Assert.Equal(totalEdits - undoCount, doc.Shapes[0].Transform.Tx, 6);
        }

        Assert.Equal(100, undoCount);
        Assert.False(undo.CanUndo);
        Assert.Equal(20, doc.Shapes[0].Transform.Tx, 6);

        int redoCount = 0;
        while (undo.Redo(doc))
        {
            redoCount++;
            Assert.Equal(20 + redoCount, doc.Shapes[0].Transform.Tx, 6);
        }

        Assert.Equal(100, redoCount);
        Assert.False(undo.CanRedo);
        Assert.Equal(totalEdits, doc.Shapes[0].Transform.Tx, 6);
    }

    [Fact]
    public void DocumentEditor_GroupAndUngroup_ReuseDetachedShapesWhilePreservingUndoIsolation()
    {
        var doc = LaserDocument.CreateDefault();
        var undo = new UndoRedoManager();
        var layerId = doc.Layers[0].Id;

        var poly = new Polyline2D(new[] { new Point2D(0, 0), new Point2D(10, 0), new Point2D(10, 10) }, isClosed: true);
        var pathA = new PathShape { LayerId = layerId, SubPaths = new List<Polyline2D> { poly } };
        var rectB = new RectangleShape { LayerId = layerId, LocalWidth = 10, LocalHeight = 5, Transform = Matrix2D.CreateTranslation(20, 0) };
        doc.Shapes.Add(pathA);
        doc.Shapes.Add(rectB);

        var group = DocumentEditor.GroupShapes(doc, new[] { pathA.Id, rectB.Id }, undo);
        Assert.NotNull(group);
        Assert.Same(pathA, group!.Children[0]);
        Assert.Same(rectB, group.Children[1]);

        group.TranslateWorld(5, 7);
        var ungrouped = DocumentEditor.UngroupShapes(doc, new[] { group.Id }, undo);
        Assert.Equal(2, ungrouped.Count);
        Assert.Same(pathA, ungrouped[0]);
        Assert.Same(rectB, ungrouped[1]);
        Assert.Equal(5, pathA.Transform.Tx, 6);
        Assert.Equal(7, pathA.Transform.Ty, 6);
        Assert.Equal(25, rectB.Transform.Tx, 6);
        Assert.Equal(7, rectB.Transform.Ty, 6);

        // Undo Ungroup restores the translated GroupShape
        Assert.True(undo.Undo(doc));
        var restoredGroup = Assert.IsType<GroupShape>(Assert.Single(doc.Shapes));
        Assert.Equal(5, restoredGroup.Transform.Tx, 6);
        Assert.Equal(7, restoredGroup.Transform.Ty, 6);
        var restoredChildPath = Assert.IsType<PathShape>(restoredGroup.Children[0]);
        Assert.Same(poly, restoredChildPath.SubPaths[0]);

        // Undo Group restores the original ungrouped shapes at their original transforms
        Assert.True(undo.Undo(doc));
        Assert.Equal(2, doc.Shapes.Count);
        Assert.Equal(0, doc.Shapes[0].Transform.Tx, 6);
        Assert.Equal(20, doc.Shapes[1].Transform.Tx, 6);
    }

    [Fact]
    public void DocumentEditor_AddLayerAndAssignShapes_SingleUndoRestoresLayersAndAssignments()
    {
        var doc = LaserDocument.CreateDefault();
        var undo = new UndoRedoManager();
        var originalLayerId = doc.Layers[0].Id;

        var shapeA = new RectangleShape { LayerId = originalLayerId, LocalWidth = 15, LocalHeight = 10 };
        var shapeB = new EllipseShape { LayerId = originalLayerId, LocalWidth = 12, LocalHeight = 12 };
        doc.Shapes.Add(shapeA);
        doc.Shapes.Add(shapeB);

        int historyEvents = 0;
        undo.HistoryChanged += () => historyEvents++;

        var newLayer = DocumentEditor.AddLayerAndAssignShapes(doc, new[] { shapeA.Id }, undo);

        Assert.Equal(1, historyEvents);
        Assert.Equal(2, doc.Layers.Count);
        Assert.Equal(newLayer.Id, shapeA.LayerId);
        Assert.Equal(originalLayerId, shapeB.LayerId);

        Assert.True(undo.Undo(doc));
        Assert.Single(doc.Layers);
        Assert.Equal(originalLayerId, doc.Layers[0].Id);
        Assert.Equal(originalLayerId, doc.Shapes[0].LayerId);
        Assert.Equal(originalLayerId, doc.Shapes[1].LayerId);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void ComputeGridArray_ReturnsExactCopiesWithoutMutatingDocument_AndOneByOnePushesZeroCheckpoints()
    {
        var doc = LaserDocument.CreateDefault();
        var undo = new UndoRedoManager();
        var rect = new RectangleShape
        {
            Name = "Cell",
            LayerId = doc.Layers[0].Id,
            LocalWidth = 10,
            LocalHeight = 5,
            Transform = Matrix2D.CreateTranslation(2, 3)
        };
        doc.Shapes.Add(rect);

        var cloned = new List<ShapeItem> { rect.CloneWithNewIds(preserveIds: true) };
        var bounds = rect.GetWorldBounds();
        var created = DocumentEditor.ComputeGridArray(cloned, bounds, rows: 2, columns: 3, xGapMm: 4, yGapMm: 6);

        Assert.Equal(5, created.Count);
        Assert.Single(doc.Shapes);
        Assert.False(undo.CanUndo);
        Assert.All(created, c => Assert.NotEqual(rect.Id, c.Id));

        // Expected stepX = 10 + 4 = 14, stepY = 5 + 6 = 11
        var lastBounds = created[^1].GetWorldBounds();
        Assert.Equal(2 + 28, lastBounds.MinX, 3);
        Assert.Equal(3 + 11, lastBounds.MinY, 3);

        // 1x1 ComputeGridArray should create 0 copies without mutating document or undo history
        var none = DocumentEditor.ComputeGridArray(cloned, bounds, rows: 1, columns: 1, xGapMm: 5, yGapMm: 5);
        Assert.Empty(none);
        Assert.Single(doc.Shapes);
        Assert.False(undo.CanUndo);
    }
}
