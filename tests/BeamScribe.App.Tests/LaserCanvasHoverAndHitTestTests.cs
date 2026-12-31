using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using BeamScribe.App.Controls;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Tests;

[Collection(WpfStaTestCollection.Name)]
public class LaserCanvasHoverAndHitTestTests
{
    [Fact]
    public void UpdateHoverCursor_RespectsLockedShapesSelectionBoundsAndHandles()
    {
        RunOnStaThread(() =>
        {
            var doc = LaserDocument.CreateDefault();
            var layerId = doc.Layers[0].Id;

            var unlockedRect = new RectangleShape
            {
                Name = "Unlocked",
                LayerId = layerId,
                LocalWidth = 20,
                LocalHeight = 20,
                Transform = Matrix2D.CreateTranslation(10, 10)
            };
            var lockedRect = new RectangleShape
            {
                Name = "Locked",
                LayerId = layerId,
                IsLocked = true,
                LocalWidth = 20,
                LocalHeight = 20,
                Transform = Matrix2D.CreateTranslation(80, 80)
            };
            doc.Shapes.Add(unlockedRect);
            doc.Shapes.Add(lockedRect);

            var selection = new SelectionState();
            var canvas = new LaserCanvasControl();
            canvas.Bind(doc, new MachineProfile(), layerId, selection);

            var farPx = new Point(500, 500);

            // Empty canvas -> Arrow
            Assert.Equal(Cursors.Arrow, canvas.UpdateHoverCursorForTest(farPx, new Point2D(200, 200)));

            // Over unlocked shape -> SizeAll
            Assert.Equal(Cursors.SizeAll, canvas.UpdateHoverCursorForTest(farPx, new Point2D(20, 20)));

            // Over locked shape -> Arrow
            Assert.Equal(Cursors.Arrow, canvas.UpdateHoverCursorForTest(farPx, new Point2D(90, 90)));

            // Multi-selection containing at least one unlocked shape -> SizeAll in gap inside selection bounds
            selection.SetSelection([unlockedRect.Id, lockedRect.Id]);
            Assert.Equal(Cursors.SizeAll, canvas.UpdateHoverCursorForTest(farPx, new Point2D(55, 55)));

            // Selection containing only locked shapes -> Arrow inside selection bounds
            selection.SelectSingle(lockedRect.Id);
            Assert.Equal(Cursors.Arrow, canvas.UpdateHoverCursorForTest(farPx, new Point2D(90, 90)));

            // Tool overrides still take priority
            canvas.ActiveTool = CanvasTool.Rectangle;
            Assert.Equal(Cursors.Cross, canvas.UpdateHoverCursorForTest(farPx, new Point2D(20, 20)));

            canvas.ActiveTool = CanvasTool.Pan;
            Assert.Equal(Cursors.SizeAll, canvas.UpdateHoverCursorForTest(farPx, new Point2D(200, 200)));
        });
    }

    [Fact]
    public void HitTestAndMarquee_IgnoreHiddenLayersAndFullyHiddenGroups_WhileKeepingMixedGroupsInteractive()
    {
        RunOnStaThread(() =>
        {
            var doc = LaserDocument.CreateDefault();
            var visibleLayer = doc.Layers[0];
            var hiddenLayer = new LaserLayer { Name = "Hidden", IsVisible = false };
            doc.Layers.Add(hiddenLayer);

            var hiddenRect = new RectangleShape
            {
                LayerId = hiddenLayer.Id,
                LocalWidth = 20,
                LocalHeight = 20,
                Transform = Matrix2D.CreateTranslation(10, 10)
            };
            var fullyHiddenGroup = new GroupShape
            {
                LayerId = visibleLayer.Id,
                Transform = Matrix2D.CreateTranslation(50, 10),
                Children = new List<ShapeItem>
                {
                    new RectangleShape { LayerId = hiddenLayer.Id, LocalWidth = 20, LocalHeight = 20 }
                }
            };
            var mixedGroup = new GroupShape
            {
                LayerId = hiddenLayer.Id,
                Transform = Matrix2D.CreateTranslation(90, 10),
                Children = new List<ShapeItem>
                {
                    new RectangleShape { LayerId = hiddenLayer.Id, LocalWidth = 20, LocalHeight = 20 },
                    new RectangleShape
                    {
                        LayerId = visibleLayer.Id,
                        LocalWidth = 20,
                        LocalHeight = 20,
                        Transform = Matrix2D.CreateTranslation(25, 0)
                    }
                }
            };

            doc.Shapes.Add(hiddenRect);
            doc.Shapes.Add(fullyHiddenGroup);
            doc.Shapes.Add(mixedGroup);

            var selection = new SelectionState();
            var canvas = new LaserCanvasControl();
            canvas.Bind(doc, new MachineProfile(), visibleLayer.Id, selection);

            var farPx = new Point(500, 500);

            Assert.Null(canvas.HitTestShapeForTest(new Point2D(20, 20)));
            Assert.Equal(Cursors.Arrow, canvas.UpdateHoverCursorForTest(farPx, new Point2D(20, 20)));

            Assert.Null(canvas.HitTestShapeForTest(new Point2D(60, 20)));
            Assert.Equal(Cursors.Arrow, canvas.UpdateHoverCursorForTest(farPx, new Point2D(60, 20)));

            Assert.Same(mixedGroup, canvas.HitTestShapeForTest(new Point2D(125, 20)));
            Assert.Equal(Cursors.SizeAll, canvas.UpdateHoverCursorForTest(farPx, new Point2D(125, 20)));

            var marqueeHits = canvas.CollectMarqueeHitsForTest(Rect2D.FromMinMax(0, 0, 200, 50));
            Assert.Equal(new[] { mixedGroup.Id }, marqueeHits);

            // Direct mutation of hiddenLayer.IsVisible is immediately observed
            hiddenLayer.IsVisible = true;
            Assert.Same(hiddenRect, canvas.HitTestShapeForTest(new Point2D(20, 20)));
            Assert.Same(fullyHiddenGroup, canvas.HitTestShapeForTest(new Point2D(60, 20)));
            Assert.Equal(3, canvas.CollectMarqueeHitsForTest(Rect2D.FromMinMax(0, 0, 200, 50)).Count);
        });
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
