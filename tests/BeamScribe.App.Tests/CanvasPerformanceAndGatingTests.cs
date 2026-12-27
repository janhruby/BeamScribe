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
        public UnsavedChangesChoice ConfirmUnsavedChanges(string documentName, string actionDescription) => UnsavedChangesChoice.DontSave;
        public bool ShowPreBurnConfirmation(PreBurnSummary summary) => true;
        public string? OpenFile(string filter) => null;
        public string? SaveFile(string filter, string defaultExt, string fileName) => null;
        public TextDialogResult? ShowTextDialog() => null;
        public GridArrayDialogResult? ShowGridArrayDialog() => null;
        public OffsetDialogResult? ShowOffsetDialog() => null;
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
        bool laserIsFiring = false,
        bool showToolpathOverlay = false,
        ToolpathJob? toolpathOverlay = null)
    {
        return new CanvasRenderState(
            doc,
            machine,
            selectedIds ?? new HashSet<Guid>(),
            Rect2D.Empty,
            ShowToolpathOverlay: showToolpathOverlay,
            ToolpathOverlay: toolpathOverlay,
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
    public void ToolpathOverlayPathCache_EmptyJobAndDispose_BehaveSafely()
    {
        var cache = new ToolpathOverlayPathCache();
        var emptyJob = new ToolpathJob();

        cache.Update(emptyJob);
        Assert.Null(cache.TravelPath);
        Assert.Null(cache.OverscanPath);
        Assert.Null(cache.CutPath);
        Assert.False(cache.HasCachedPaths);
        Assert.Equal(0, cache.CachedMoveCount);
        Assert.Equal(0, cache.RebuildCount);

        cache.Dispose();
        cache.Dispose();

        Assert.Throws<ObjectDisposedException>(() => cache.Update(emptyJob));
    }

    [Fact]
    public void ToolpathOverlayPathCache_ReusesPathsForSameJob_AndInvalidatesOnChangeOrReset()
    {
        var layerId = Guid.NewGuid();
        var job1 = new ToolpathJob();
        job1.Moves.Add(new ToolpathMove(new Point2D(10, 10), new Point2D(50, 10), IsTravel: true, IsOverscan: false, 3000, 0, layerId));
        job1.Moves.Add(new ToolpathMove(new Point2D(50, 10), new Point2D(60, 10), IsTravel: false, IsOverscan: true, 1200, 0, layerId));
        job1.Moves.Add(new ToolpathMove(new Point2D(60, 10), new Point2D(120, 10), IsTravel: false, IsOverscan: false, 600, 800, layerId));

        using var cache = new ToolpathOverlayPathCache();

        cache.Update(job1);
        Assert.Equal(1, cache.RebuildCount);
        Assert.Equal(3, cache.CachedMoveCount);
        Assert.True(cache.HasCachedPaths);
        var travel1 = cache.TravelPath;
        var overscan1 = cache.OverscanPath;
        var cut1 = cache.CutPath;
        Assert.NotNull(travel1);
        Assert.NotNull(overscan1);
        Assert.NotNull(cut1);

        // Same job reference and move count reuses cached SKPath snapshots
        cache.Update(job1);
        Assert.Equal(1, cache.RebuildCount);
        Assert.Same(travel1, cache.TravelPath);
        Assert.Same(overscan1, cache.OverscanPath);
        Assert.Same(cut1, cache.CutPath);

        // Mutating Moves.Count invalidates and rebuilds
        job1.Moves.Add(new ToolpathMove(new Point2D(120, 10), new Point2D(120, 40), IsTravel: false, IsOverscan: false, 600, 800, layerId));
        cache.Update(job1);
        Assert.Equal(2, cache.RebuildCount);
        Assert.Equal(4, cache.CachedMoveCount);

        // Replacing with a different ToolpathJob instance invalidates and rebuilds
        var job2 = new ToolpathJob();
        job2.Moves.Add(new ToolpathMove(new Point2D(20, 20), new Point2D(80, 20), IsTravel: false, IsOverscan: false, 600, 800, layerId));
        cache.Update(job2);
        Assert.Equal(3, cache.RebuildCount);
        Assert.Equal(1, cache.CachedMoveCount);
        Assert.Null(cache.TravelPath);
        Assert.Null(cache.OverscanPath);
        Assert.NotNull(cache.CutPath);

        // Reset releases native snapshots immediately
        cache.Reset();
        Assert.False(cache.HasCachedPaths);
        Assert.Equal(0, cache.CachedMoveCount);
        Assert.Null(cache.TravelPath);
        Assert.Null(cache.OverscanPath);
        Assert.Null(cache.CutPath);

        // Re-updating after Reset rebuilds cleanly
        cache.Update(job2);
        Assert.Equal(4, cache.RebuildCount);
        Assert.NotNull(cache.CutPath);
    }

    [Fact]
    public void CanvasRenderer_ToolpathOverlay_ReusesCacheAcrossPanZoomAndLaserUpdates_AndResetsWhenHidden()
    {
        var doc = LaserDocument.CreateDefault();
        var layerId = doc.Layers[0].Id;
        var machine = new MachineProfile { WorkAreaWidthMm = 400, WorkAreaHeightMm = 400 };
        var viewport = new CanvasViewport();
        viewport.ZoomToFit(824, 624, 400, 400);

        var job1 = new ToolpathJob();
        job1.Moves.Add(new ToolpathMove(new Point2D(20, 40), new Point2D(100, 40), IsTravel: true, IsOverscan: false, 3000, 0, layerId));
        job1.Moves.Add(new ToolpathMove(new Point2D(100, 40), new Point2D(120, 40), IsTravel: false, IsOverscan: true, 1200, 0, layerId));
        job1.Moves.Add(new ToolpathMove(new Point2D(120, 40), new Point2D(220, 40), IsTravel: false, IsOverscan: false, 600, 800, layerId));

        using var surface = SKSurface.Create(new SKImageInfo(824, 624));
        var renderer = new CanvasRenderer();
        try
        {
            var overlayState = CreateRenderState(doc, machine, showToolpathOverlay: true, toolpathOverlay: job1);
            renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, overlayState);
            Assert.Equal(1, renderer.ToolpathOverlayRebuildCount);
            Assert.True(renderer.HasCachedToolpathOverlay);

            // Pan repaint reuses cached toolpath paths
            viewport.PanBy(15, -10);
            renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, overlayState);
            Assert.Equal(1, renderer.ToolpathOverlayRebuildCount);

            // Zoom repaint reuses cached toolpath paths
            viewport.ZoomAtPoint(new Point(400, 300), 120);
            renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, overlayState);
            Assert.Equal(1, renderer.ToolpathOverlayRebuildCount);

            // Live laser head update reuses cached toolpath paths
            var laserState = CreateRenderState(
                doc,
                machine,
                laserHeadPosMm: new Point2D(150, 40),
                laserIsFiring: true,
                showToolpathOverlay: true,
                toolpathOverlay: job1);
            renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, laserState);
            Assert.Equal(1, renderer.ToolpathOverlayRebuildCount);

            // Replacing ToolpathOverlay invalidates and rebuilds
            var job2 = new ToolpathJob();
            job2.Moves.Add(new ToolpathMove(new Point2D(30, 80), new Point2D(250, 80), IsTravel: false, IsOverscan: false, 600, 800, layerId));
            var job2State = CreateRenderState(doc, machine, showToolpathOverlay: true, toolpathOverlay: job2);
            renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, job2State);
            Assert.Equal(2, renderer.ToolpathOverlayRebuildCount);
            Assert.True(renderer.HasCachedToolpathOverlay);

            // Hiding overlay releases cached paths immediately
            var hiddenState = CreateRenderState(doc, machine, showToolpathOverlay: false, toolpathOverlay: job2);
            renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, hiddenState);
            Assert.False(renderer.HasCachedToolpathOverlay);
            Assert.Equal(2, renderer.ToolpathOverlayRebuildCount);

            // Re-enabling overlay rebuilds
            renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, job2State);
            Assert.True(renderer.HasCachedToolpathOverlay);
            Assert.Equal(3, renderer.ToolpathOverlayRebuildCount);

            // Clearing ToolpathOverlay releases cached paths
            var nullOverlayState = CreateRenderState(doc, machine, showToolpathOverlay: true, toolpathOverlay: null);
            renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, nullOverlayState);
            Assert.False(renderer.HasCachedToolpathOverlay);
        }
        finally
        {
            renderer.Dispose();
            renderer.Dispose();
        }

        Assert.False(renderer.HasCachedToolpathOverlay);
    }

    [Fact]
    public void CanvasRenderer_ToolpathOverlay_DrawsVisiblePixelsForTravelOverscanAndCutMoves()
    {
        var doc = LaserDocument.CreateDefault();
        var layerId = doc.Layers[0].Id;
        var machine = new MachineProfile { WorkAreaWidthMm = 400, WorkAreaHeightMm = 400 };
        var viewport = new CanvasViewport { ShowGrid = false };
        viewport.ZoomToFit(824, 624, 400, 400);

        var job = new ToolpathJob();
        job.Moves.Add(new ToolpathMove(new Point2D(50, 100), new Point2D(350, 100), IsTravel: true, IsOverscan: false, 3000, 0, layerId));
        job.Moves.Add(new ToolpathMove(new Point2D(50, 200), new Point2D(350, 200), IsTravel: false, IsOverscan: true, 1200, 0, layerId));
        job.Moves.Add(new ToolpathMove(new Point2D(50, 300), new Point2D(350, 300), IsTravel: false, IsOverscan: false, 600, 800, layerId));

        using var baselineSurface = SKSurface.Create(new SKImageInfo(824, 624));
        using var overlaySurface = SKSurface.Create(new SKImageInfo(824, 624));
        using var renderer = new CanvasRenderer();

        renderer.Render(baselineSurface.Canvas, 824, 824f, 624f, viewport, CreateRenderState(doc, machine, showToolpathOverlay: false, toolpathOverlay: job));
        renderer.Render(overlaySurface.Canvas, 824, 824f, 624f, viewport, CreateRenderState(doc, machine, showToolpathOverlay: true, toolpathOverlay: job));

        using var baselineImage = baselineSurface.Snapshot();
        using var overlayImage = overlaySurface.Snapshot();
        using var baselineBitmap = SKBitmap.FromImage(baselineImage);
        using var overlayBitmap = SKBitmap.FromImage(overlayImage);

        int CountChangedPixelsAlongRow(double worldY)
        {
            var start = viewport.WorldToScreen(new Point2D(60, worldY));
            var end = viewport.WorldToScreen(new Point2D(340, worldY));
            int minX = Math.Clamp((int)Math.Floor(Math.Min(start.X, end.X)), 0, 823);
            int maxX = Math.Clamp((int)Math.Ceiling(Math.Max(start.X, end.X)), 0, 823);
            int centerY = Math.Clamp((int)Math.Round(start.Y), 1, 622);

            int changed = 0;
            for (int x = minX; x <= maxX; x++)
            {
                bool columnChanged = false;
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (baselineBitmap.GetPixel(x, centerY + dy) != overlayBitmap.GetPixel(x, centerY + dy))
                    {
                        columnChanged = true;
                        break;
                    }
                }
                if (columnChanged) changed++;
            }
            return changed;
        }

        Assert.True(CountChangedPixelsAlongRow(100) > 20, "Expected visible travel overlay pixels.");
        Assert.True(CountChangedPixelsAlongRow(200) > 50, "Expected visible overscan overlay pixels.");
        Assert.True(CountChangedPixelsAlongRow(300) > 50, "Expected visible cut overlay pixels.");
    }

    [Fact]
    public void CanvasRenderer_ToolpathOverlay_40000Moves_MaintainsZeroWarmRebuildsAcrossPanAndZoom()
    {
        var doc = LaserDocument.CreateDefault();
        var layerId = doc.Layers[0].Id;
        var machine = new MachineProfile { WorkAreaWidthMm = 400, WorkAreaHeightMm = 400 };
        var viewport = new CanvasViewport();
        viewport.ZoomToFit(1200, 900, 400, 400);

        var job = new ToolpathJob();
        for (int i = 0; i < 40_000; i++)
        {
            double x0 = 10 + (i % 200) * 1.8;
            double y0 = 10 + (i / 200) * 1.8;
            double x1 = x0 + 1.5;
            double y1 = y0 + 0.5;
            bool isTravel = (i % 10) == 0;
            bool isOverscan = !isTravel && (i % 10) == 1;
            job.Moves.Add(new ToolpathMove(
                new Point2D(x0, y0),
                new Point2D(x1, y1),
                isTravel,
                isOverscan,
                isTravel ? 3000 : 1200,
                isTravel || isOverscan ? 0 : 800,
                layerId));
        }

        using var surface = SKSurface.Create(new SKImageInfo(1200, 900));
        using var renderer = new CanvasRenderer();
        var state = CreateRenderState(doc, machine, showToolpathOverlay: true, toolpathOverlay: job);

        renderer.Render(surface.Canvas, 1200, 1200f, 900f, viewport, state);
        Assert.Equal(1, renderer.ToolpathOverlayRebuildCount);
        Assert.True(renderer.HasCachedToolpathOverlay);

        var sw = Stopwatch.StartNew();
        for (int frame = 0; frame < 10; frame++)
        {
            viewport.PanBy(3.0, -2.0);
            viewport.ZoomAtPoint(new Point(600, 450), (frame & 1) == 0 ? 120 : -120);
            renderer.Render(surface.Canvas, 1200, 1200f, 900f, viewport, state);
            Assert.Equal(1, renderer.ToolpathOverlayRebuildCount);
        }
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds >= 0);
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

    [Fact]
    public void CanvasRenderer_Render_AppliesDragDeltaPreviewWithZeroRebuildsAndUpdatedCulling()
    {
        var doc = LaserDocument.CreateDefault();
        var layerId = doc.Layers[0].Id;

        var selectedEllipse = new EllipseShape
        {
            LayerId = layerId,
            LocalWidth = 40,
            LocalHeight = 40,
            Transform = Matrix2D.CreateTranslation(50, 50)
        };
        var selectedGroup = new GroupShape
        {
            LayerId = layerId,
            Transform = Matrix2D.CreateTranslation(120, 60),
            Children = new List<ShapeItem>
            {
                new RectangleShape { LayerId = layerId, LocalWidth = 20, LocalHeight = 20 }
            }
        };
        var unselectedRect = new RectangleShape
        {
            LayerId = layerId,
            LocalWidth = 30,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(220, 80)
        };
        var offscreenSelected = new RectangleShape
        {
            LayerId = layerId,
            LocalWidth = 20,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(2000, 2000)
        };

        doc.Shapes.Add(selectedEllipse);
        doc.Shapes.Add(selectedGroup);
        doc.Shapes.Add(unselectedRect);
        doc.Shapes.Add(offscreenSelected);

        var selectedIds = new HashSet<Guid> { selectedEllipse.Id, selectedGroup.Id };
        var machine = new MachineProfile { WorkAreaWidthMm = 400, WorkAreaHeightMm = 400 };
        var viewport = new CanvasViewport();
        viewport.ZoomToFit(824, 624, 400, 400);

        using var surface = SKSurface.Create(new SKImageInfo(824, 624));
        using var renderer = new CanvasRenderer();

        // Initial warm render
        var baseState = CreateRenderState(doc, machine, selectedIds);
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, baseState);
        Assert.Equal(3, renderer.LastDrawnLeafCount);
        Assert.Equal(1, renderer.LastCulledShapeCount);
        Assert.Equal(3, renderer.LastRebuiltPathCount);

        // Repeated move, rotate, and scale drag previews must perform zero SKPath rebuilds
        Matrix2D[] dragDeltas =
        [
            Matrix2D.CreateTranslation(15, 10),
            Matrix2D.CreateTranslation(45, -20),
            Matrix2D.CreateRotationDegrees(30, 100, 70),
            Matrix2D.CreateRotationDegrees(75, 100, 70),
            Matrix2D.CreateScale(1.5, 1.5, 50, 50),
            Matrix2D.CreateScale(0.75, 1.25, 50, 50)
        ];

        foreach (var delta in dragDeltas)
        {
            var dragState = baseState with { DragDeltaMatrix = delta };
            renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, dragState);
            Assert.Equal(3, renderer.LastDrawnLeafCount);
            Assert.Equal(0, renderer.LastRebuiltPathCount);
        }

        // Dragging selected shapes off-screen must cull them using preview-transformed bounds
        var offscreenDeltaState = baseState with { DragDeltaMatrix = Matrix2D.CreateTranslation(5000, 5000) };
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, offscreenDeltaState);
        Assert.Equal(1, renderer.LastDrawnLeafCount);
        Assert.Equal(3, renderer.LastCulledShapeCount);
        Assert.Equal(0, renderer.LastRebuiltPathCount);

        // Dragging an initially off-screen selected shape into the viewport must draw it
        var offscreenOnlyIds = new HashSet<Guid> { offscreenSelected.Id };
        var pullIntoViewState = CreateRenderState(doc, machine, offscreenOnlyIds) with
        {
            DragDeltaMatrix = Matrix2D.CreateTranslation(-1900, -1900)
        };
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, pullIntoViewState);
        Assert.Equal(4, renderer.LastDrawnLeafCount);
        Assert.Equal(0, renderer.LastCulledShapeCount);
        Assert.Equal(1, renderer.LastRebuiltPathCount);

        // Subsequent drag frames for the newly cached shape also perform zero rebuilds
        var pullFurtherState = pullIntoViewState with
        {
            DragDeltaMatrix = Matrix2D.CreateTranslation(-1880, -1890)
        };
        renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, pullFurtherState);
        Assert.Equal(4, renderer.LastDrawnLeafCount);
        Assert.Equal(0, renderer.LastRebuiltPathCount);
    }

    [Fact]
    public void TransformBarViewModel_SyncFromInteractivePreview_UpdatesFieldsWithoutScanningDocument()
    {
        int documentAccesses = 0;
        var selection = new SelectionState();
        var undoRedo = new BeamScribe.Core.Editing.UndoRedoManager();
        var vm = new TransformBarViewModel(
            () =>
            {
                documentAccesses++;
                throw new InvalidOperationException("Document must not be scanned during interactive drag preview.");
            },
            selection,
            undoRedo,
            () => { });

        // Single rounded rectangle move/resize/rotate preview
        vm.SyncFromInteractivePreview(new InteractiveTransformPreview(
            Bounds: new Rect2D(25.5, 40.25, 80.0, 30.5),
            SelectedCount: 1,
            SingleShapeName: "Rounded Rect",
            SingleRotationDegrees: 45.0,
            SingleCornerRadius: 6.25));

        Assert.Equal(0, documentAccesses);
        Assert.True(vm.HasSelection);
        Assert.True(vm.CanEditCornerRadius);
        Assert.Equal("25.50", vm.NumX);
        Assert.Equal("40.25", vm.NumY);
        Assert.Equal("80.00", vm.NumW);
        Assert.Equal("30.50", vm.NumH);
        Assert.Equal("45.0", vm.NumRot);
        Assert.Equal("6.25", vm.NumCornerRadius);
        Assert.Equal("Rounded Rect (80.0 × 30.5 mm)", vm.SelectionStatusText);

        // Multi-shape preview
        vm.SyncFromInteractivePreview(new InteractiveTransformPreview(
            Bounds: new Rect2D(10.0, 20.0, 120.0, 90.0),
            SelectedCount: 5,
            SingleShapeName: null,
            SingleRotationDegrees: null,
            SingleCornerRadius: null));

        Assert.Equal(0, documentAccesses);
        Assert.True(vm.HasSelection);
        Assert.False(vm.CanEditCornerRadius);
        Assert.Equal("10.00", vm.NumX);
        Assert.Equal("20.00", vm.NumY);
        Assert.Equal("120.00", vm.NumW);
        Assert.Equal("90.00", vm.NumH);
        Assert.Equal("0.0", vm.NumRot);
        Assert.Equal("5 items (120.0 × 90.0 mm)", vm.SelectionStatusText);
    }
}
