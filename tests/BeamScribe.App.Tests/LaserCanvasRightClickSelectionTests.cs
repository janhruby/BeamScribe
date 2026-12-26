using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using BeamScribe.App.Controls;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Tests;

public class LaserCanvasRightClickSelectionTests
{
    [Fact]
    public void HandleRightMouseDown_UnselectedShape_SelectsShapeAndMarksHandledWithoutContextMenu()
    {
        RunOnStaThread(() =>
        {
            var (canvas, rect1, rect2, selection) = CreateCanvasWithTwoRectangles();
            selection.SelectSingle(rect1.Id);

            int contextMenuRequests = 0;
            canvas.ShapeContextMenuRequested += _ => contextMenuRequests++;

            bool handled = canvas.HandleRightMouseDown(new Point2D(90, 90));

            Assert.True(handled);
            Assert.Equal(rect2.Id, Assert.Single(selection.SelectedIds));
            Assert.Equal(0, contextMenuRequests);
        });
    }

    [Fact]
    public void HandleRightMouseUp_UnselectedShape_SelectsShapeRaisesContextMenuAndMarksHandled()
    {
        RunOnStaThread(() =>
        {
            var (canvas, rect1, rect2, selection) = CreateCanvasWithTwoRectangles();
            selection.SelectSingle(rect1.Id);

            LaserCanvasControl? requestedBy = null;
            int contextMenuRequests = 0;
            canvas.ShapeContextMenuRequested += sender =>
            {
                requestedBy = sender;
                contextMenuRequests++;
            };

            bool handled = canvas.HandleRightMouseUp(new Point2D(90, 90));

            Assert.True(handled);
            Assert.Equal(rect2.Id, Assert.Single(selection.SelectedIds));
            Assert.Equal(1, contextMenuRequests);
            Assert.Same(canvas, requestedBy);
        });
    }

    [Fact]
    public void HandleRightClick_AlreadySelectedShape_PreservesSelectionAndRaisesContextMenuOnUp()
    {
        RunOnStaThread(() =>
        {
            var (canvas, rect1, rect2, selection) = CreateCanvasWithTwoRectangles();
            selection.SetSelection([rect1.Id, rect2.Id]);

            int selectionChanges = 0;
            selection.Changed += () => selectionChanges++;

            int contextMenuRequests = 0;
            canvas.ShapeContextMenuRequested += _ => contextMenuRequests++;

            bool downHandled = canvas.HandleRightMouseDown(new Point2D(20, 20));

            Assert.True(downHandled);
            Assert.Equal(2, selection.SelectedIds.Count);
            Assert.Contains(rect1.Id, selection.SelectedIds);
            Assert.Contains(rect2.Id, selection.SelectedIds);
            Assert.Equal(0, selectionChanges);
            Assert.Equal(0, contextMenuRequests);

            bool upHandled = canvas.HandleRightMouseUp(new Point2D(20, 20));

            Assert.True(upHandled);
            Assert.Equal(2, selection.SelectedIds.Count);
            Assert.Contains(rect1.Id, selection.SelectedIds);
            Assert.Contains(rect2.Id, selection.SelectedIds);
            Assert.Equal(0, selectionChanges);
            Assert.Equal(1, contextMenuRequests);
        });
    }

    [Fact]
    public void HandleRightClick_InsideMultiSelectionBounds_PreservesSelectionAndRaisesContextMenuOnUp()
    {
        RunOnStaThread(() =>
        {
            var (canvas, rect1, rect2, selection) = CreateCanvasWithTwoRectangles();
            selection.SetSelection([rect1.Id, rect2.Id]);

            int selectionChanges = 0;
            selection.Changed += () => selectionChanges++;

            int contextMenuRequests = 0;
            canvas.ShapeContextMenuRequested += _ => contextMenuRequests++;

            // Point (55, 55) is in the empty gap between rect1 [10..30] and rect2 [80..100],
            // but inside their combined multi-selection bounding box [10..100].
            var gapPoint = new Point2D(55, 55);

            bool downHandled = canvas.HandleRightMouseDown(gapPoint);

            Assert.True(downHandled);
            Assert.Equal(2, selection.SelectedIds.Count);
            Assert.Equal(0, selectionChanges);
            Assert.Equal(0, contextMenuRequests);

            bool upHandled = canvas.HandleRightMouseUp(gapPoint);

            Assert.True(upHandled);
            Assert.Equal(2, selection.SelectedIds.Count);
            Assert.Equal(0, selectionChanges);
            Assert.Equal(1, contextMenuRequests);
        });
    }

    [Fact]
    public void HandleRightClick_EmptyCanvasOrOutsideSingleSelection_LeavesSelectionUnchangedAndSkipsContextMenu()
    {
        RunOnStaThread(() =>
        {
            var (canvas, rect1, _, selection) = CreateCanvasWithTwoRectangles();

            int contextMenuRequests = 0;
            canvas.ShapeContextMenuRequested += _ => contextMenuRequests++;

            // Empty canvas with no selection
            Assert.False(canvas.HandleRightMouseDown(new Point2D(200, 200)));
            Assert.False(canvas.HandleRightMouseUp(new Point2D(200, 200)));
            Assert.Empty(selection.SelectedIds);
            Assert.Equal(0, contextMenuRequests);

            // Outside a single selected shape
            selection.SelectSingle(rect1.Id);
            int selectionChanges = 0;
            selection.Changed += () => selectionChanges++;

            Assert.False(canvas.HandleRightMouseDown(new Point2D(55, 55)));
            Assert.False(canvas.HandleRightMouseUp(new Point2D(55, 55)));
            Assert.Equal(rect1.Id, Assert.Single(selection.SelectedIds));
            Assert.Equal(0, selectionChanges);
            Assert.Equal(0, contextMenuRequests);
        });
    }

    [Fact]
    public void HandleRightMouseUp_DuringActiveDrag_SuppressesSelectionUpdateAndContextMenu()
    {
        RunOnStaThread(() =>
        {
            var (canvas, rect1, rect2, selection) = CreateCanvasWithTwoRectangles();
            selection.SelectSingle(rect1.Id);

            int contextMenuRequests = 0;
            canvas.ShapeContextMenuRequested += _ => contextMenuRequests++;

            canvas.BeginMoveDragForTest(new Point2D(20, 20));

            bool handledDuringDrag = canvas.HandleRightMouseUp(new Point2D(90, 90));

            Assert.False(handledDuringDrag);
            Assert.Equal(rect1.Id, Assert.Single(selection.SelectedIds));
            Assert.Equal(0, contextMenuRequests);

            // Once drag ends, right-click up resumes normal behavior
            canvas.CommitMutationDrag();

            bool handledAfterDrag = canvas.HandleRightMouseUp(new Point2D(90, 90));

            Assert.True(handledAfterDrag);
            Assert.Equal(rect2.Id, Assert.Single(selection.SelectedIds));
            Assert.Equal(1, contextMenuRequests);
        });
    }

    private static (LaserCanvasControl Canvas, RectangleShape Rect1, RectangleShape Rect2, SelectionState Selection)
        CreateCanvasWithTwoRectangles()
    {
        var doc = LaserDocument.CreateDefault();
        Guid layerId = doc.Layers[0].Id;

        var rect1 = new RectangleShape
        {
            Name = "Rect1",
            LayerId = layerId,
            LocalWidth = 20,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(10, 10)
        };
        var rect2 = new RectangleShape
        {
            Name = "Rect2",
            LayerId = layerId,
            LocalWidth = 20,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(80, 80)
        };
        doc.Shapes.Add(rect1);
        doc.Shapes.Add(rect2);

        var selection = new SelectionState();
        var canvas = new LaserCanvasControl();
        canvas.Bind(doc, new MachineProfile(), layerId, selection);

        return (canvas, rect1, rect2, selection);
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure != null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
