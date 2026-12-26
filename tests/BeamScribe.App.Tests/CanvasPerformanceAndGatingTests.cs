using System;
using System.Collections.Generic;
using System.IO;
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
