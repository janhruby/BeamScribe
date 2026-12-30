using System;
using System.Collections.Generic;
using System.IO;
using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;
using BeamScribe.App.Views;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;
using SkiaSharp;

namespace BeamScribe.App.Tests;

public class GCodePreviewTests
{
    private sealed class FakeDialogService : IDialogService
    {
        public string? SaveFileResult { get; set; }
        public string? LastSaveFilter { get; private set; }
        public string? LastSaveDefaultExt { get; private set; }
        public string? LastSaveFileName { get; private set; }
        public int SaveFileCallCount { get; private set; }

        public void ShowInfo(string message, string title) { }
        public void ShowError(string message, string title) { }
        public bool ConfirmInfo(string message, string title) => true;
        public bool ConfirmWarning(string message, string title) => true;
        public UnsavedChangesChoice ConfirmUnsavedChanges(string documentName, string actionDescription) => UnsavedChangesChoice.DontSave;
        public CustomGCodeImportChoice ConfirmImportedCustomGCode(IReadOnlyList<ImportedProfileCustomGCode> profilesWithCustomGCode) => CustomGCodeImportChoice.AcceptCustomGCode;
        public bool ShowPreBurnConfirmation(PreBurnSummary summary) => true;
        public string? OpenFile(string filter) => null;
        public string? SaveFile(string filter, string defaultExt, string fileName)
        {
            SaveFileCallCount++;
            LastSaveFilter = filter;
            LastSaveDefaultExt = defaultExt;
            LastSaveFileName = fileName;
            return SaveFileResult;
        }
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
    public void ViewModel_ExposesGCodeLinesDirectly_AndPopulatesSummary()
    {
        var layerId = Guid.NewGuid();
        var layers = new[]
        {
            new LaserLayer { Id = layerId, Name = "Cut", ColorHex = "#E11D48" }
        };
        var job = new ToolpathJob
        {
            Bounds = new Rect2D(0, 0, 50, 25),
            TotalCutDistanceMm = 150.5,
            TotalTravelDistanceMm = 42.2,
            EstimatedDuration = TimeSpan.FromSeconds(125)
        };
        job.Moves.Add(new ToolpathMove(new Point2D(0, 0), new Point2D(10, 0), IsTravel: true, IsOverscan: false, FeedRate: 3000, PowerS: 0, LayerId: layerId));
        job.Moves.Add(new ToolpathMove(new Point2D(10, 0), new Point2D(50, 25), IsTravel: false, IsOverscan: false, FeedRate: 600, PowerS: 800, LayerId: layerId));

        IReadOnlyList<string> lines = ["G21", "G90", "G0 X10 Y0", "G1 X50 Y25 S800 F600"];
        var machine = new MachineProfile { WorkAreaWidthMm = 400, WorkAreaHeightMm = 400 };

        var vm = new GCodePreviewViewModel(job, machine, layers, lines, new FakeDialogService());

        Assert.Same(lines, vm.GCodeLines);
        Assert.Equal(2, vm.MaxMoveIndex);
        Assert.Equal(2, vm.ScrubMoveIndex);
        Assert.Equal("4 lines (2 segments)", vm.LineCountText);
        Assert.Equal($"{150.5} mm", vm.CutDistanceText);
        Assert.Equal($"{42.2} mm", vm.TravelDistanceText);
        Assert.Equal("2m 5s", vm.EstimatedTimeText);
        Assert.Equal("None", vm.WarningsText);
        Assert.Equal("#E11D48", vm.LayerColors[layerId]);
    }

    [Fact]
    public void ViewModel_EmptyJob_InitializesCleanly()
    {
        var job = new ToolpathJob();
        var machine = new MachineProfile();
        IReadOnlyList<string> lines = Array.Empty<string>();

        var vm = new GCodePreviewViewModel(job, machine, Array.Empty<LaserLayer>(), lines, new FakeDialogService());

        Assert.Empty(vm.GCodeLines);
        Assert.Equal(0, vm.MaxMoveIndex);
        Assert.Equal(0, vm.ScrubMoveIndex);
        Assert.Equal("Empty", vm.BoundsText);
        Assert.Equal("0 lines (0 segments)", vm.LineCountText);
    }

    [Fact]
    public void ViewModel_MaxEstimatedDuration_FormatsWithoutOverflowOrTruncation()
    {
        var job = new ToolpathJob
        {
            EstimatedDuration = TimeSpan.MaxValue
        };

        var vm = new GCodePreviewViewModel(job, new MachineProfile(), Array.Empty<LaserLayer>(), Array.Empty<string>(), new FakeDialogService());

        Assert.Equal("256204778h 48m 5s", vm.EstimatedTimeText);
    }

    [Fact]
    public async Task ExportGCodeCommand_WhenConfirmed_WritesLinesAndUsesExpectedDialogArgs()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"BeamScribe_GCodePreview_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string outPath = Path.Combine(tempDir, "exported.gcode");
            var dialogs = new FakeDialogService { SaveFileResult = outPath };
            IReadOnlyList<string> lines = ["G21", "G90", "G0 X0 Y0", "M2"];
            var vm = new GCodePreviewViewModel(new ToolpathJob(), new MachineProfile(), Array.Empty<LaserLayer>(), lines, dialogs);

            await vm.ExportGCodeCommand.ExecuteAsync(null);

            Assert.Equal(1, dialogs.SaveFileCallCount);
            Assert.Equal("G-Code Files (*.gcode;*.nc)|*.gcode;*.nc|All Files (*.*)|*.*", dialogs.LastSaveFilter);
            Assert.Equal(".gcode", dialogs.LastSaveDefaultExt);
            Assert.Equal("laser_job.gcode", dialogs.LastSaveFileName);
            Assert.True(File.Exists(outPath));
            Assert.Equal(lines, File.ReadAllLines(outPath));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ExportGCodeCommand_WhenCanceled_DoesNotWriteFile()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"BeamScribe_GCodePreview_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dialogs = new FakeDialogService { SaveFileResult = null };
            IReadOnlyList<string> lines = ["G21", "G90"];
            var vm = new GCodePreviewViewModel(new ToolpathJob(), new MachineProfile(), Array.Empty<LaserLayer>(), lines, dialogs);

            await vm.ExportGCodeCommand.ExecuteAsync(null);

            Assert.Equal(1, dialogs.SaveFileCallCount);
            Assert.Empty(Directory.GetFiles(tempDir));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ParseLayerColors_ParsesValidHex_AndFallsBackToDefaultOnInvalidOrEmpty()
    {
        var validId = Guid.NewGuid();
        var alphaId = Guid.NewGuid();
        var invalidId = Guid.NewGuid();
        var emptyId = Guid.NewGuid();
        var whitespaceId = Guid.NewGuid();

        var parsed = GCodePreviewWindow.ParseLayerColors(new Dictionary<Guid, string>
        {
            [validId] = "#DC2626",
            [alphaId] = "#8016A34A",
            [invalidId] = "not-a-color",
            [emptyId] = string.Empty,
            [whitespaceId] = "   "
        });

        Assert.Equal(new SKColor(0xDC, 0x26, 0x26), parsed[validId]);
        Assert.Equal(new SKColor(0x16, 0xA3, 0x4A, 0x80), parsed[alphaId]);
        Assert.Equal(GCodePreviewWindow.DefaultCutColor, parsed[invalidId]);
        Assert.Equal(GCodePreviewWindow.DefaultCutColor, parsed[emptyId]);
        Assert.Equal(GCodePreviewWindow.DefaultCutColor, parsed[whitespaceId]);
        Assert.Equal(GCodePreviewWindow.DefaultCutColor, GCodePreviewWindow.ParseLayerColor(null));
    }

    [Fact]
    public void PathCache_EmptyJobAndTinyCanvas_SkipBuildingWithoutThrowing()
    {
        using var cache = new ToolpathPreviewPathCache();
        var colors = new Dictionary<Guid, SKColor>();
        var emptyMoves = Array.Empty<ToolpathMove>();

        cache.Update(emptyMoves, 0, 800, 600, 400, 400, colors);
        Assert.Null(cache.TravelPath);
        Assert.Null(cache.OverscanPath);
        Assert.Empty(cache.CutPathsByColor);
        Assert.Null(cache.HeadPoint);
        Assert.Equal(0, cache.CachedMoveCount);

        var moves = new[]
        {
            new ToolpathMove(new Point2D(0, 0), new Point2D(50, 50), false, false, 600, 800, Guid.NewGuid())
        };
        cache.Update(moves, 1, 0, 0, 400, 400, colors);
        cache.Update(moves, 1, 19, 400, 400, 400, colors);
        cache.Update(moves, 1, 400, 19, 400, 400, colors);

        Assert.Equal(0, cache.CachedMoveCount);
        Assert.Null(cache.HeadPoint);
    }

    [Fact]
    public void PathCache_AppendsOnForwardScrub_AndResetsOnBackwardScrubOrResize()
    {
        var layerA = Guid.NewGuid();
        var layerB = Guid.NewGuid();
        var missingLayer = Guid.NewGuid();
        var colorA = new SKColor(0xE1, 0x1D, 0x48);
        var colorB = new SKColor(0x16, 0xA3, 0x4A);
        var colors = new Dictionary<Guid, SKColor>
        {
            [layerA] = colorA,
            [layerB] = colorB
        };

        var moves = new[]
        {
            new ToolpathMove(new Point2D(0, 0), new Point2D(10, 10), IsTravel: true, IsOverscan: false, 3000, 0, layerA),
            new ToolpathMove(new Point2D(10, 10), new Point2D(20, 10), IsTravel: false, IsOverscan: true, 1200, 0, layerA),
            new ToolpathMove(new Point2D(20, 10), new Point2D(60, 10), IsTravel: false, IsOverscan: false, 600, 800, layerA),
            new ToolpathMove(new Point2D(60, 10), new Point2D(60, 50), IsTravel: false, IsOverscan: false, 600, 800, layerB),
            new ToolpathMove(new Point2D(60, 50), new Point2D(20, 50), IsTravel: false, IsOverscan: false, 600, 800, missingLayer)
        };

        using var cache = new ToolpathPreviewPathCache();

        // Initial build up to 2 moves
        cache.Update(moves, 2, 800, 600, 400, 400, colors);
        Assert.Equal(2, cache.CachedMoveCount);
        Assert.Equal(1, cache.RebuildCount);
        Assert.NotNull(cache.TravelPath);
        Assert.NotNull(cache.OverscanPath);
        Assert.Empty(cache.CutPathsByColor);

        // Forward scrub appends without full rebuild
        cache.Update(moves, 5, 800, 600, 400, 400, colors);
        Assert.Equal(5, cache.CachedMoveCount);
        Assert.Equal(1, cache.RebuildCount);
        Assert.True(cache.CutPathsByColor.ContainsKey(colorA));
        Assert.True(cache.CutPathsByColor.ContainsKey(colorB));
        Assert.True(cache.CutPathsByColor.ContainsKey(GCodePreviewWindow.DefaultCutColor));
        Assert.NotNull(cache.HeadPoint);

        // Same index/size returns same cached path snapshot instance
        var cachedTravel = cache.TravelPath;
        cache.Update(moves, 5, 800, 600, 400, 400, colors);
        Assert.Same(cachedTravel, cache.TravelPath);
        Assert.Equal(1, cache.RebuildCount);

        // Backward scrub resets and rebuilds
        cache.Update(moves, 3, 800, 600, 400, 400, colors);
        Assert.Equal(3, cache.CachedMoveCount);
        Assert.Equal(2, cache.RebuildCount);
        Assert.NotNull(cache.CutPathsByColor[colorA]);
        Assert.Null(cache.CutPathsByColor[colorB]);

        // Resize resets and rebuilds
        var boundsBeforeResize = cache.TravelPath!.Bounds;
        cache.Update(moves, 3, 1200, 900, 400, 400, colors);
        Assert.Equal(3, cache.CachedMoveCount);
        Assert.Equal(3, cache.RebuildCount);
        Assert.NotEqual(boundsBeforeResize, cache.TravelPath!.Bounds);

        // Scrubbing to 0 clears paths and head point
        cache.Update(moves, 0, 1200, 900, 400, 400, colors);
        Assert.Equal(0, cache.CachedMoveCount);
        Assert.Null(cache.TravelPath);
        Assert.Null(cache.OverscanPath);
        Assert.Null(cache.HeadPoint);
    }

    [Fact]
    public void PathCache_Dispose_IsIdempotent_AndPreventsFurtherUpdates()
    {
        var cache = new ToolpathPreviewPathCache();
        cache.Dispose();
        cache.Dispose();

        Assert.Throws<ObjectDisposedException>(() =>
            cache.Update(Array.Empty<ToolpathMove>(), 0, 800, 600, 400, 400, new Dictionary<Guid, SKColor>()));
    }
}
