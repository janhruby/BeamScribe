using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using BeamScribe.App.Controls;
using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Grbl;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;
using SkiaSharp;

namespace BeamScribe.App.Tests;

public class CanvasPerformanceAndGatingTests
{
    private sealed class StubDialogService : IDialogService
    {
        public void ShowInfo(string message, string title) { }
        public void ShowError(string message, string title) { }
        public bool ConfirmInfo(string message, string title) => true;
        public bool ConfirmWarning(string message, string title) => true;
        public string? OpenFile(string filter) => null;
        public string? SaveFile(string filter, string defaultExt, string fileName) => null;
        public TextDialogResult? ShowTextDialog() => null;
        public GridArrayDialogResult? ShowGridArrayDialog() => null;
        public void ShowPresetsDialog(JsonStore store, LaserLayer? targetLayer, Action onApplied, Action? onBeforeApply = null) { }
        public MachineProfile? ShowMachineSettingsDialog(JsonStore store, Guid? activeProfileId) => null;
        public void ShowGCodePreview(ToolpathJob job, MachineProfile machine, IEnumerable<LaserLayer> layers, IReadOnlyList<string> gcode) { }
        public bool ShowImportValidationDialog(string fileName, ImportResult result) => true;
        public void ShowAboutDialog(AboutDialogInfo info, Action? onCheckForUpdates = null) { }
    }

    [Fact]
    public void ComputeVisibleWorldBounds_ReturnsEmptyForZeroView_AndAccurateBoundsWhenVisible()
    {
        var viewport = new CanvasViewport();
        viewport.ZoomToFit(824, 624, 400, 400);

        Assert.True(CanvasRenderer.ComputeVisibleWorldBounds(viewport, 0, 0).IsEmpty);
        Assert.True(CanvasRenderer.ComputeVisibleWorldBounds(viewport, CanvasViewport.RulerPx, 600).IsEmpty);

        var visible = CanvasRenderer.ComputeVisibleWorldBounds(viewport, 824, 624);
        Assert.False(visible.IsEmpty);
        Assert.True(visible.Contains(new Point2D(0, 0)));
        Assert.True(visible.Contains(new Point2D(400, 400)));
        Assert.False(visible.Contains(new Point2D(5000, 5000)));
    }

    [Fact]
    public void CanvasRenderer_Render_SkipsOffScreenShapesAndPreservesTextCache()
    {
        var doc = LaserDocument.CreateDefault();
        var layerId = doc.Layers[0].Id;

        var visibleRect = new RectangleShape
        {
            LayerId = layerId,
            LocalWidth = 20,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(50, 50)
        };
        var offscreenRect = new RectangleShape
        {
            LayerId = layerId,
            LocalWidth = 20,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(5000, 5000)
        };
        var groupedVisible = new RectangleShape
        {
            LayerId = layerId,
            LocalWidth = 10,
            LocalHeight = 10,
            Transform = Matrix2D.CreateTranslation(100, 100)
        };
        var groupedOffscreen = new RectangleShape
        {
            LayerId = layerId,
            LocalWidth = 10,
            LocalHeight = 10,
            Transform = Matrix2D.CreateTranslation(4000, 4000)
        };
        var group = new GroupShape
        {
            LayerId = layerId,
            Children = new List<ShapeItem> { groupedVisible, groupedOffscreen }
        };

        doc.Shapes.Add(visibleRect);
        doc.Shapes.Add(offscreenRect);
        doc.Shapes.Add(group);

        var machine = new MachineProfile { WorkAreaWidthMm = 400, WorkAreaHeightMm = 400 };
        var viewport = new CanvasViewport();
        viewport.ZoomToFit(824, 624, 400, 400);

        var state = new CanvasRenderState(
            doc,
            machine,
            new HashSet<Guid>(),
            Rect2D.Empty,
            ShowToolpathOverlay: false,
            ToolpathOverlay: null,
            LaserHeadPosMm: null,
            LaserIsFiring: false,
            IsMarquee: false,
            IsDrawPreview: false,
            ActiveTool: CanvasTool.Select,
            DragStartWorld: Point2D.Zero,
            DragCurrentWorld: Point2D.Zero,
            ShiftPressed: false);

        using var surface = SKSurface.Create(new SKImageInfo(824, 624));
        using var renderer = new CanvasRenderer();
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);

        Assert.Equal(2, renderer.LastDrawnLeafCount);
        Assert.Equal(2, renderer.LastCulledShapeCount);
        Assert.Equal(2, renderer.LastRebuiltPathCount);
        Assert.Equal(2, renderer.CachedLeafPathCount);
    }

    private static CanvasRenderState CreateRenderState(
        LaserDocument doc,
        MachineProfile machine,
        IReadOnlySet<Guid>? selectedIds = null,
        Point2D? laserHeadPosMm = null,
        bool laserIsFiring = false)
    {
        return new CanvasRenderState(
            doc,
            machine,
            selectedIds ?? new HashSet<Guid>(),
            Rect2D.Empty,
            ShowToolpathOverlay: false,
            ToolpathOverlay: null,
            LaserHeadPosMm: laserHeadPosMm,
            LaserIsFiring: laserIsFiring,
            IsMarquee: false,
            IsDrawPreview: false,
            ActiveTool: CanvasTool.Select,
            DragStartWorld: Point2D.Zero,
            DragCurrentWorld: Point2D.Zero,
            ShiftPressed: false);
    }

    [Fact]
    public void CanvasRenderer_Render_ReusesCachedPathsAcrossPanZoomAndLaserHeadUpdates()
    {
        var doc = LaserDocument.CreateDefault();
        var lineLayer = doc.Layers[0];
        var fillLayer = new LaserLayer { Name = "Fill", ColorHex = "#16A34A", Mode = LaserOperationMode.Fill };
        var dashedLayer = new LaserLayer { Name = "Dashed", ColorHex = "#DC2626", Mode = LaserOperationMode.Dashed, DashLengthMm = 4.0, DashGapMm = 2.0 };
        doc.Layers.Add(fillLayer);
        doc.Layers.Add(dashedLayer);

        doc.Shapes.Add(new RectangleShape { LayerId = lineLayer.Id, LocalWidth = 20, LocalHeight = 20, Transform = Matrix2D.CreateTranslation(40, 40) });
        doc.Shapes.Add(new RectangleShape { LayerId = fillLayer.Id, LocalWidth = 20, LocalHeight = 20, Transform = Matrix2D.CreateTranslation(80, 40) });
        doc.Shapes.Add(new RectangleShape { LayerId = dashedLayer.Id, LocalWidth = 20, LocalHeight = 20, Transform = Matrix2D.CreateTranslation(120, 40) });
        doc.Shapes.Add(new EllipseShape { LayerId = dashedLayer.Id, LocalWidth = 20, LocalHeight = 16, Transform = Matrix2D.CreateTranslation(160, 40) });
        doc.Shapes.Add(new GroupShape
        {
            LayerId = lineLayer.Id,
            Transform = Matrix2D.CreateTranslation(200, 40),
            Children = new List<ShapeItem>
            {
                new RectangleShape { LayerId = lineLayer.Id, LocalWidth = 15, LocalHeight = 15 }
            }
        });

        var machine = new MachineProfile { WorkAreaWidthMm = 400, WorkAreaHeightMm = 400 };
        var viewport = new CanvasViewport();
        viewport.ZoomToFit(824, 624, 400, 400);

        using var surface = SKSurface.Create(new SKImageInfo(824, 624));
        using var renderer = new CanvasRenderer();

        var state = CreateRenderState(doc, machine);
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(5, renderer.LastDrawnLeafCount);
        Assert.Equal(5, renderer.LastRebuiltPathCount);
        Assert.Equal(5, renderer.CachedLeafPathCount);
        Assert.Equal(1, renderer.CachedDashEffectCount);

        // Pan repaint: zero path rebuilds
        viewport.PanBy(12, -8);
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(5, renderer.LastDrawnLeafCount);
        Assert.Equal(0, renderer.LastRebuiltPathCount);

        // Zoom repaint: zero path rebuilds
        viewport.ZoomAtPoint(new Point(400, 300), 120);
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(5, renderer.LastDrawnLeafCount);
        Assert.Equal(0, renderer.LastRebuiltPathCount);

        // Live laser head repaints: zero path rebuilds
        var headState1 = CreateRenderState(doc, machine, laserHeadPosMm: new Point2D(100, 100), laserIsFiring: false);
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, headState1);
        Assert.Equal(0, renderer.LastRebuiltPathCount);

        var headState2 = CreateRenderState(doc, machine, laserHeadPosMm: new Point2D(105, 110), laserIsFiring: true);
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, headState2);
        Assert.Equal(0, renderer.LastRebuiltPathCount);
    }

    [Fact]
    public void CanvasRenderer_Render_InvalidatesCachedPathOnShapeMoveResizeRotateFlipAndGroupEdits()
    {
        var doc = LaserDocument.CreateDefault();
        var layerId = doc.Layers[0].Id;

        var rect = new RectangleShape
        {
            LayerId = layerId,
            LocalWidth = 30,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(100, 100)
        };
        var groupChild = new RectangleShape
        {
            LayerId = layerId,
            LocalWidth = 15,
            LocalHeight = 15,
            Transform = Matrix2D.CreateTranslation(10, 10)
        };
        var group = new GroupShape
        {
            LayerId = layerId,
            Transform = Matrix2D.CreateTranslation(200, 150),
            Children = new List<ShapeItem> { groupChild }
        };

        doc.Shapes.Add(rect);
        doc.Shapes.Add(group);

        var machine = new MachineProfile { WorkAreaWidthMm = 400, WorkAreaHeightMm = 400 };
        var viewport = new CanvasViewport();
        viewport.ZoomToFit(824, 624, 400, 400);
        var state = CreateRenderState(doc, machine);

        using var surface = SKSurface.Create(new SKImageInfo(824, 624));
        using var renderer = new CanvasRenderer();

        // Initial build
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(2, renderer.LastRebuiltPathCount);

        // Warm frame
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(0, renderer.LastRebuiltPathCount);

        // Move
        rect.TranslateWorld(10, 5);
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(1, renderer.LastRebuiltPathCount);
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(0, renderer.LastRebuiltPathCount);

        // Resize
        rect.ScaleAroundAnchor(AnchorPoint.Center, 45, 30);
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(1, renderer.LastRebuiltPathCount);
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(0, renderer.LastRebuiltPathCount);

        // Rotate
        rect.RotateAroundCenter(25);
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(1, renderer.LastRebuiltPathCount);
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(0, renderer.LastRebuiltPathCount);

        // Flip horizontal & vertical
        rect.FlipHorizontal(100);
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(1, renderer.LastRebuiltPathCount);

        rect.FlipVertical(100);
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(1, renderer.LastRebuiltPathCount);

        // Group transform edit
        group.TranslateWorld(5, -5);
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(1, renderer.LastRebuiltPathCount);
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(0, renderer.LastRebuiltPathCount);

        // Group child geometry edit
        groupChild.LocalWidth = 25;
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(1, renderer.LastRebuiltPathCount);
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(0, renderer.LastRebuiltPathCount);
    }

    [Fact]
    public void CanvasRenderer_Render_ClearsAndEvictsCachedPathsOnDocumentSwitchDeletionAndDispose()
    {
        var doc1 = LaserDocument.CreateDefault();
        var layer1 = doc1.Layers[0];
        layer1.Mode = LaserOperationMode.Dashed;
        layer1.DashLengthMm = 3.0;
        layer1.DashGapMm = 2.0;

        var shapeA = new RectangleShape { LayerId = layer1.Id, LocalWidth = 20, LocalHeight = 20, Transform = Matrix2D.CreateTranslation(50, 50) };
        var shapeB = new RectangleShape { LayerId = layer1.Id, LocalWidth = 20, LocalHeight = 20, Transform = Matrix2D.CreateTranslation(120, 50) };
        doc1.Shapes.Add(shapeA);
        doc1.Shapes.Add(shapeB);

        var doc2 = LaserDocument.CreateDefault();
        doc2.Shapes.Add(new RectangleShape { LayerId = doc2.Layers[0].Id, LocalWidth = 30, LocalHeight = 30, Transform = Matrix2D.CreateTranslation(80, 80) });

        var machine = new MachineProfile { WorkAreaWidthMm = 400, WorkAreaHeightMm = 400 };
        var viewport = new CanvasViewport();
        viewport.ZoomToFit(824, 624, 400, 400);

        using var surface = SKSurface.Create(new SKImageInfo(824, 624));
        var renderer = new CanvasRenderer();
        try
        {
            var state1 = CreateRenderState(doc1, machine);
            renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state1);
            Assert.Equal(2, renderer.CachedLeafPathCount);
            Assert.Equal(1, renderer.CachedDashEffectCount);

            // Delete shapeB and advance frames until eviction threshold is reached
            doc1.Shapes.Remove(shapeB);
            for (int i = 1; i < CanvasRenderer.LeafPathEvictionThresholdFrames; i++)
            {
                renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state1);
                Assert.Equal(2, renderer.CachedLeafPathCount);
                Assert.Equal(0, renderer.LastRebuiltPathCount);
            }

            renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state1);
            Assert.Equal(1, renderer.CachedLeafPathCount);
            Assert.Equal(0, renderer.LastRebuiltPathCount);

            // Document switch clears old cache immediately
            var state2 = CreateRenderState(doc2, machine);
            renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state2);
            Assert.Equal(1, renderer.CachedLeafPathCount);
            Assert.Equal(1, renderer.LastRebuiltPathCount);
        }
        finally
        {
            renderer.Dispose();
        }

        Assert.Equal(0, renderer.CachedLeafPathCount);
        Assert.Equal(0, renderer.CachedDashEffectCount);
    }

    [Fact]
    public void CanvasRenderer_Render_AppliesInPlaceLayerEditsWithoutPathRebuilds()
    {
        var doc = LaserDocument.CreateDefault();
        var layer = doc.Layers[0];
        doc.Shapes.Add(new RectangleShape { LayerId = layer.Id, LocalWidth = 40, LocalHeight = 30, Transform = Matrix2D.CreateTranslation(80, 80) });

        var machine = new MachineProfile { WorkAreaWidthMm = 400, WorkAreaHeightMm = 400 };
        var viewport = new CanvasViewport();
        viewport.ZoomToFit(824, 624, 400, 400);
        var state = CreateRenderState(doc, machine);

        using var surface = SKSurface.Create(new SKImageInfo(824, 624));
        using var renderer = new CanvasRenderer();

        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(1, renderer.LastRebuiltPathCount);

        layer.ColorHex = "#EF4444";
        layer.Mode = LaserOperationMode.Fill;
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(0, renderer.LastRebuiltPathCount);

        layer.Mode = LaserOperationMode.Dashed;
        layer.DashLengthMm = 5.0;
        layer.DashGapMm = 2.5;
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(0, renderer.LastRebuiltPathCount);
        Assert.Equal(1, renderer.CachedDashEffectCount);

        // Solid-stroke fallback when DashGapMm <= 1e-4
        layer.DashGapMm = 0.0;
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);
        Assert.Equal(0, renderer.LastRebuiltPathCount);
    }

    [Fact]
    public void CanvasRenderer_Render_2000LeafWorkload_MaintainsZeroWarmRebuilds()
    {
        var doc = LaserDocument.CreateDefault();
        var lineLayer = doc.Layers[0];
        var fillLayer = new LaserLayer { Name = "Fill", ColorHex = "#16A34A", Mode = LaserOperationMode.Fill };
        var dashedLayer = new LaserLayer { Name = "Dashed", ColorHex = "#DC2626", Mode = LaserOperationMode.Dashed, DashLengthMm = 2.5, DashGapMm = 1.5 };
        doc.Layers.Add(fillLayer);
        doc.Layers.Add(dashedLayer);

        Guid[] layerIds = { lineLayer.Id, fillLayer.Id, dashedLayer.Id };
        for (int i = 0; i < 2000; i++)
        {
            int col = i % 50;
            int row = i / 50;
            double x = 10 + col * 7.5;
            double y = 10 + row * 9.5;
            Guid layerId = layerIds[i % layerIds.Length];

            if ((i & 1) == 0)
            {
                doc.Shapes.Add(new RectangleShape
                {
                    LayerId = layerId,
                    LocalWidth = 5.5,
                    LocalHeight = 6.5,
                    Transform = Matrix2D.CreateTranslation(x, y)
                });
            }
            else
            {
                doc.Shapes.Add(new EllipseShape
                {
                    LayerId = layerId,
                    LocalWidth = 5.0,
                    LocalHeight = 6.0,
                    Transform = Matrix2D.CreateTranslation(x, y)
                });
            }
        }

        var machine = new MachineProfile { WorkAreaWidthMm = 400, WorkAreaHeightMm = 400 };
        var viewport = new CanvasViewport();
        viewport.ZoomToFit(1200, 900, 400, 400);

        using var surface = SKSurface.Create(new SKImageInfo(1200, 900));
        using var renderer = new CanvasRenderer();

        var initialState = CreateRenderState(doc, machine);
        renderer.Render(surface.Canvas, 1200, 1200f, 900f, viewport, initialState);
        Assert.Equal(2000, renderer.LastDrawnLeafCount);
        Assert.Equal(2000, renderer.LastRebuiltPathCount);
        Assert.Equal(2000, renderer.CachedLeafPathCount);
        Assert.Equal(1, renderer.CachedDashEffectCount);

        var sw = Stopwatch.StartNew();
        for (int frame = 0; frame < 10; frame++)
        {
            viewport.PanBy(2.0, -1.5);
            var frameState = CreateRenderState(
                doc,
                machine,
                laserHeadPosMm: new Point2D(50 + frame * 10, 50 + frame * 5),
                laserIsFiring: (frame & 1) == 0);
            renderer.Render(surface.Canvas, 1200, 1200f, 900f, viewport, frameState);
            Assert.Equal(0, renderer.LastRebuiltPathCount);
            Assert.True(renderer.LastDrawnLeafCount > 0);
        }
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds >= 0);
    }

    [Fact]
    public void CanvasRenderer_Render_ExtremeWorkAreaDimensions_BoundsGridLineIterations()
    {
        var doc = LaserDocument.CreateDefault();
        var machine = new MachineProfile
        {
            WorkAreaWidthMm = 1e12,
            WorkAreaHeightMm = 1e12
        };
        var viewport = new CanvasViewport { ShowGrid = true, GridSpacingMm = 1.0 };
        viewport.ZoomToFit(824, 624, 400, 400);

        var state = new CanvasRenderState(
            doc,
            machine,
            new HashSet<Guid>(),
            Rect2D.Empty,
            ShowToolpathOverlay: false,
            ToolpathOverlay: null,
            LaserHeadPosMm: null,
            LaserIsFiring: false,
            IsMarquee: false,
            IsDrawPreview: false,
            ActiveTool: CanvasTool.Select,
            DragStartWorld: Point2D.Zero,
            DragCurrentWorld: Point2D.Zero,
            ShiftPressed: false);

        using var surface = SKSurface.Create(new SKImageInfo(824, 624));
        using var renderer = new CanvasRenderer();
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, state);

        Assert.InRange(renderer.LastDrawnGridLineCount, 1, CanvasRenderer.MaxGridLinesPerAxis * 2);
    }

    [Fact]
    public void MachineControlViewModel_ApplyGrblStatus_GatesRepeatedIdenticalPolls()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeAppTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            var doc = LaserDocument.CreateDefault();
            var machine = new MachineProfile();
            var store = new JsonStore(tempDir);
            var settings = store.LoadSettings();

            using var vm = new MachineControlViewModel(
                () => doc,
                () => machine,
                settings,
                store,
                new StubDialogService());

            int moveEvents = 0;
            Point2D? lastPos = null;
            bool lastFiring = false;
            vm.LaserHeadMoved += (pos, firing) =>
            {
                moveEvents++;
                lastPos = pos;
                lastFiring = firing;
            };

            var idleStatus = new GrblStatus(
                GrblState.Idle,
                new Position3D(10, 20, 0),
                new Position3D(10, 20, 0),
                new Position3D(0, 0, 0),
                FeedRate: 0,
                SpindleS: 0);

            // First poll emits initial laser head state
            vm.ApplyGrblStatus(idleStatus);
            Assert.Equal(1, moveEvents);
            Assert.Equal(new Point2D(10, 20), lastPos);
            Assert.False(lastFiring);

            // Repeated identical idle polls must NOT emit LaserHeadMoved
            vm.ApplyGrblStatus(idleStatus);
            vm.ApplyGrblStatus(idleStatus);
            vm.ApplyGrblStatus(idleStatus);
            Assert.Equal(1, moveEvents);

            // Moving laser head emits once
            var movedStatus = new GrblStatus(
                GrblState.Run,
                new Position3D(15, 25, 0),
                new Position3D(15, 25, 0),
                new Position3D(0, 0, 0),
                FeedRate: 1000,
                SpindleS: 0);
            vm.ApplyGrblStatus(movedStatus);
            vm.ApplyGrblStatus(movedStatus);
            Assert.Equal(2, moveEvents);
            Assert.Equal(new Point2D(15, 25), lastPos);
            Assert.False(lastFiring);

            // Changing firing state emits once
            var firingStatus = new GrblStatus(
                GrblState.Run,
                new Position3D(15, 25, 0),
                new Position3D(15, 25, 0),
                new Position3D(0, 0, 0),
                FeedRate: 1000,
                SpindleS: 500);
            vm.ApplyGrblStatus(firingStatus);
            vm.ApplyGrblStatus(firingStatus);
            Assert.Equal(3, moveEvents);
            Assert.True(lastFiring);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
