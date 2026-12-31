using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using BeamScribe.App.Controls;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Tests;

[Collection(WpfStaTestCollection.Name)]
public class LaserCanvasRightClickSelectionTests
{
    [Fact]
    public void HandleRightMouseDown_UnselectedShape_LeavesSelectionUnchangedAndMarksHandledWithoutContextMenu()
    {
        RunOnStaThread(() =>
        {
            var (canvas, rect1, _, selection) = CreateCanvasWithTwoRectangles();
            selection.SelectSingle(rect1.Id);

            int selectionChanges = 0;
            selection.Changed += () => selectionChanges++;

            int contextMenuRequests = 0;
            canvas.ShapeContextMenuRequested += _ => contextMenuRequests++;

            bool handled = canvas.HandleRightMouseDown(new Point2D(90, 90));

            Assert.True(handled);
            Assert.Equal(rect1.Id, Assert.Single(selection.SelectedIds));
            Assert.Equal(0, selectionChanges);
            Assert.Equal(0, contextMenuRequests);
        });
    }

    [Fact]
    public void HandleRightClick_UnselectedShape_SelectsShapeAndRaisesContextMenuOnUp()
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

            bool downHandled = canvas.HandleRightMouseDown(new Point2D(90, 90));
            Assert.True(downHandled);
            Assert.Equal(rect1.Id, Assert.Single(selection.SelectedIds));
            Assert.Equal(0, contextMenuRequests);

            bool upHandled = canvas.HandleRightMouseUp(new Point2D(90, 90));

            Assert.True(upHandled);
            Assert.Equal(rect2.Id, Assert.Single(selection.SelectedIds));
            Assert.Equal(1, contextMenuRequests);
            Assert.Same(canvas, requestedBy);
        });
    }

    [Fact]
    public void HandleRightClick_ReleasedOffTargetOutsideCanvasOrAfterLostCapture_AbortsSelectionAndContextMenu()
    {
        RunOnStaThread(() =>
        {
            var (canvas, rect1, _, selection) = CreateCanvasWithTwoRectangles();
            selection.SelectSingle(rect1.Id);

            int selectionChanges = 0;
            selection.Changed += () => selectionChanges++;

            int contextMenuRequests = 0;
            canvas.ShapeContextMenuRequested += _ => contextMenuRequests++;

            // Release on empty canvas
            Assert.True(canvas.HandleRightMouseDown(new Point2D(90, 90)));
            Assert.False(canvas.HandleRightMouseUp(new Point2D(200, 200)));

            // Release on a different shape
            Assert.True(canvas.HandleRightMouseDown(new Point2D(90, 90)));
            Assert.False(canvas.HandleRightMouseUp(new Point2D(20, 20)));

            // Release outside canvas bounds
            Assert.True(canvas.HandleRightMouseDown(new Point2D(90, 90)));
            Assert.False(canvas.HandleRightMouseUp(new Point2D(90, 90), isInsideCanvas: false));

            // Lost mouse capture clears pending right-click
            Assert.True(canvas.HandleRightMouseDown(new Point2D(90, 90)));
            canvas.HandleLostMouseCaptureForTest();
            Assert.False(canvas.HandleRightMouseUp(new Point2D(90, 90)));

            Assert.Equal(rect1.Id, Assert.Single(selection.SelectedIds));
            Assert.Equal(0, selectionChanges);
            Assert.Equal(0, contextMenuRequests);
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

            // Once drag ends, right-click down + up resumes normal behavior
            canvas.CommitMutationDrag();

            Assert.True(canvas.HandleRightMouseDown(new Point2D(90, 90)));
            Assert.Equal(rect1.Id, Assert.Single(selection.SelectedIds));

            bool handledAfterDrag = canvas.HandleRightMouseUp(new Point2D(90, 90));

            Assert.True(handledAfterDrag);
            Assert.Equal(rect2.Id, Assert.Single(selection.SelectedIds));
            Assert.Equal(1, contextMenuRequests);
        });
    }

    [Fact]
    public void LeftClick_TextTool_DefersInvocationToPointerUpAndAbortsOnDragCanvasExitOrLostCapture()
    {
        RunOnStaThread(() =>
        {
            var (canvas, _, _, _) = CreateCanvasWithTwoRectangles();
            canvas.ActiveTool = CanvasTool.Text;
            canvas.SnapToGrid = false;

            int requests = 0;
            Point2D? lastWorld = null;
            canvas.TextToolRequested += pt =>
            {
                requests++;
                lastWorld = pt;
            };

            // Down must not invoke TextToolRequested
            canvas.HandleLeftMouseDown(new Point(100, 100), new Point2D(40, 40));
            Assert.Equal(0, requests);

            // Up within drag threshold inside canvas invokes TextToolRequested
            canvas.HandlePointerUp(new Point(101, 101), new Point2D(41, 41), isInsideCanvas: true);
            Assert.Equal(1, requests);
            Assert.Equal(new Point2D(41, 41), lastWorld);

            // Moving past system drag threshold aborts activation
            double pastThresholdX = 100 + SystemParameters.MinimumHorizontalDragDistance + 2.0;
            canvas.HandleLeftMouseDown(new Point(100, 100), new Point2D(40, 40));
            canvas.HandlePointerUp(new Point(pastThresholdX, 100), new Point2D(50, 40), isInsideCanvas: true);
            Assert.Equal(1, requests);

            // Releasing outside SkCanvas aborts activation
            canvas.HandleLeftMouseDown(new Point(100, 100), new Point2D(40, 40));
            canvas.HandlePointerUp(new Point(100, 100), new Point2D(40, 40), isInsideCanvas: false);
            Assert.Equal(1, requests);

            // Losing mouse capture clears pending text click
            canvas.HandleLeftMouseDown(new Point(100, 100), new Point2D(40, 40));
            canvas.HandleLostMouseCaptureForTest();
            canvas.HandlePointerUp(new Point(100, 100), new Point2D(40, 40), isInsideCanvas: true);
            Assert.Equal(1, requests);
        });
    }

    [Fact]
    public void LeftClick_ShapeSelection_DefersToPointerUpAndAbortsOnTargetExitCanvasExitOrLostCapture()
    {
        RunOnStaThread(() =>
        {
            var (canvas, rect1, rect2, selection) = CreateCanvasWithTwoRectangles();
            selection.SelectSingle(rect1.Id);

            // Down on unselected shape leaves selection unchanged
            canvas.HandleLeftMouseDown(new Point(100, 100), new Point2D(90, 90));
            Assert.Equal(rect1.Id, Assert.Single(selection.SelectedIds));

            // Up on same shape inside canvas selects it
            canvas.HandlePointerUp(new Point(100, 100), new Point2D(90, 90), isInsideCanvas: true);
            Assert.Equal(rect2.Id, Assert.Single(selection.SelectedIds));

            // Shift+down on another shape defers toggle until up on same target
            canvas.HandleLeftMouseDown(new Point(30, 30), new Point2D(20, 20), shift: true);
            Assert.Equal(rect2.Id, Assert.Single(selection.SelectedIds));

            canvas.HandlePointerUp(new Point(30, 30), new Point2D(20, 20), isInsideCanvas: true);
            Assert.Equal(2, selection.SelectedIds.Count);
            Assert.Contains(rect1.Id, selection.SelectedIds);
            Assert.Contains(rect2.Id, selection.SelectedIds);

            // Shift+down then release off-target aborts toggle
            canvas.HandleLeftMouseDown(new Point(30, 30), new Point2D(20, 20), shift: true);
            canvas.HandlePointerUp(new Point(200, 200), new Point2D(200, 200), isInsideCanvas: true);
            Assert.Equal(2, selection.SelectedIds.Count);

            // Locked shape press then release off-target aborts selection
            rect2.IsLocked = true;
            selection.SelectSingle(rect1.Id);
            canvas.HandleLeftMouseDown(new Point(100, 100), new Point2D(90, 90));
            canvas.HandleMouseMove(new Point(200, 200), new Point2D(200, 200));
            canvas.HandlePointerUp(new Point(200, 200), new Point2D(200, 200), isInsideCanvas: true);
            Assert.Equal(rect1.Id, Assert.Single(selection.SelectedIds));

            // Releasing outside SkCanvas aborts selection
            rect2.IsLocked = false;
            canvas.HandleLeftMouseDown(new Point(100, 100), new Point2D(90, 90));
            canvas.HandlePointerUp(new Point(100, 100), new Point2D(90, 90), isInsideCanvas: false);
            Assert.Equal(rect1.Id, Assert.Single(selection.SelectedIds));

            // Losing mouse capture aborts pending selection
            canvas.HandleLeftMouseDown(new Point(100, 100), new Point2D(90, 90));
            canvas.HandleLostMouseCaptureForTest();
            canvas.HandlePointerUp(new Point(100, 100), new Point2D(90, 90), isInsideCanvas: true);
            Assert.Equal(rect1.Id, Assert.Single(selection.SelectedIds));
        });
    }

    [Fact]
    public void LeftClick_EmptyCanvas_DefersClearToPointerUpAndSkipsClearOutsideCanvas()
    {
        RunOnStaThread(() =>
        {
            var (canvas, rect1, _, selection) = CreateCanvasWithTwoRectangles();
            selection.SelectSingle(rect1.Id);

            // Down on empty canvas does not clear selection
            canvas.HandleLeftMouseDown(new Point(200, 200), new Point2D(200, 200));
            Assert.Equal(rect1.Id, Assert.Single(selection.SelectedIds));

            // Releasing outside SkCanvas skips clearing selection
            canvas.HandlePointerUp(new Point(-10, 200), new Point2D(200, 200), isInsideCanvas: false);
            Assert.Equal(rect1.Id, Assert.Single(selection.SelectedIds));

            // Releasing inside SkCanvas clears selection
            canvas.HandleLeftMouseDown(new Point(200, 200), new Point2D(200, 200));
            Assert.Equal(rect1.Id, Assert.Single(selection.SelectedIds));
            canvas.HandlePointerUp(new Point(200, 200), new Point2D(200, 200), isInsideCanvas: true);
            Assert.Empty(selection.SelectedIds);

            // Shift+click on empty canvas preserves selection
            selection.SelectSingle(rect1.Id);
            canvas.HandleLeftMouseDown(new Point(200, 200), new Point2D(200, 200), shift: true);
            canvas.HandlePointerUp(new Point(200, 200), new Point2D(200, 200), isInsideCanvas: true);
            Assert.Equal(rect1.Id, Assert.Single(selection.SelectedIds));
        });
    }

    [Fact]
    public void LeftDrag_UnselectedUnlockedShape_PromotesToMoveDragAndMovesShapeCleanly()
    {
        RunOnStaThread(() =>
        {
            var (canvas, rect1, rect2, selection) = CreateCanvasWithTwoRectangles();
            canvas.SnapToGrid = false;
            selection.SelectSingle(rect1.Id);

            int mutations = 0;
            canvas.DocumentMutated += () => mutations++;

            // Down on unselected unlocked rect2 leaves selection unchanged
            canvas.HandleLeftMouseDown(new Point(100, 100), new Point2D(90, 90));
            Assert.Equal(rect1.Id, Assert.Single(selection.SelectedIds));

            // Small move within drag threshold does not promote to drag
            canvas.HandleMouseMove(new Point(101, 100), new Point2D(91, 90));
            Assert.Equal(rect1.Id, Assert.Single(selection.SelectedIds));
            Assert.Equal(0, mutations);

            // Move past drag threshold selects rect2 and promotes to MoveShapes drag
            double dragX = 100 + SystemParameters.MinimumHorizontalDragDistance + 10.0;
            canvas.HandleMouseMove(new Point(dragX, 100), new Point2D(105, 90));
            Assert.Equal(rect2.Id, Assert.Single(selection.SelectedIds));

            // Pointer up commits the move cleanly
            canvas.HandlePointerUp(new Point(dragX, 100), new Point2D(105, 90), isInsideCanvas: true);
            Assert.Equal(1, mutations);
            Assert.Equal(95.0, rect2.GetWorldBounds().MinX, precision: 3);
            Assert.Equal(80.0, rect2.GetWorldBounds().MinY, precision: 3);
        });
    }

    [Fact]
    public void LeftDrag_Marquee_PreservesReplaceAndShiftAddSelectionBehavior()
    {
        RunOnStaThread(() =>
        {
            var (canvas, rect1, rect2, selection) = CreateCanvasWithTwoRectangles();
            selection.SelectSingle(rect1.Id);

            // Marquee drag without Shift replaces selection on up
            canvas.HandleLeftMouseDown(new Point(70, 70), new Point2D(70, 70));
            Assert.Equal(rect1.Id, Assert.Single(selection.SelectedIds));

            canvas.HandleMouseMove(new Point(110, 110), new Point2D(110, 110));
            Assert.Equal(rect1.Id, Assert.Single(selection.SelectedIds));

            canvas.HandlePointerUp(new Point(110, 110), new Point2D(110, 110), isInsideCanvas: true);
            Assert.Equal(rect2.Id, Assert.Single(selection.SelectedIds));

            // Marquee drag with Shift adds to existing selection on up
            canvas.HandleLeftMouseDown(new Point(0, 0), new Point2D(0, 0), shift: true);
            canvas.HandleMouseMove(new Point(40, 40), new Point2D(40, 40), shift: true);
            canvas.HandlePointerUp(new Point(40, 40), new Point2D(40, 40), isInsideCanvas: true);

            Assert.Equal(2, selection.SelectedIds.Count);
            Assert.Contains(rect1.Id, selection.SelectedIds);
            Assert.Contains(rect2.Id, selection.SelectedIds);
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
