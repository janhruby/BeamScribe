using System;
using System.Collections.Generic;
using System.IO;
using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;

namespace BeamScribe.App.Tests;

public class LayersViewModelUndoTests
{
    private sealed class NoOpDialogService : IDialogService
    {
        public Action<JsonStore, LaserLayer?, Action, Action?>? OnShowPresetsDialog { get; set; }

        public void ShowInfo(string message, string title) { }
        public void ShowError(string message, string title) { }
        public bool ConfirmInfo(string message, string title) => true;
        public bool ConfirmWarning(string message, string title) => true;
        public UnsavedChangesChoice ConfirmUnsavedChanges(string documentName, string actionDescription) => UnsavedChangesChoice.DontSave;
        public CustomGCodeImportChoice ConfirmImportedCustomGCode(IReadOnlyList<ImportedProfileCustomGCode> profilesWithCustomGCode) => CustomGCodeImportChoice.AcceptCustomGCode;
        public bool ShowPreBurnConfirmation(PreBurnSummary summary) => true;
        public string? OpenFile(string filter) => null;
        public string? SaveFile(string filter, string defaultExt, string fileName) => null;
        public TextDialogResult? ShowTextDialog() => null;
        public GridArrayDialogResult? ShowGridArrayDialog() => null;
        public OffsetDialogResult? ShowOffsetDialog() => null;
        public void ShowPresetsDialog(JsonStore store, LaserLayer? targetLayer, Action onApplied, Action? onBeforeApply = null)
            => OnShowPresetsDialog?.Invoke(store, targetLayer, onApplied, onBeforeApply);
        public MachineProfile? ShowMachineSettingsDialog(JsonStore store, Guid? activeProfileId) => null;
        public void ShowGCodePreview(ToolpathJob job, MachineProfile machine, IEnumerable<LaserLayer> layers, IReadOnlyList<string> gcode) { }
        public bool ShowImportValidationDialog(string fileName, ImportResult result) => true;
        public void ShowAboutDialog(AboutDialogInfo info, Action? onCheckForUpdates = null) { }
    }

    [Fact]
    public void AddLayerAndAssignSelected_PushesSingleCheckpointAndSingleUndoRestoresState()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"BeamScribe_LayersVmTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var doc = LaserDocument.CreateDefault();
            var originalLayerId = doc.Layers[0].Id;
            var rect = new RectangleShape { LayerId = originalLayerId, LocalWidth = 20, LocalHeight = 10 };
            var ellipse = new EllipseShape { LayerId = originalLayerId, LocalWidth = 10, LocalHeight = 10 };
            doc.Shapes.Add(rect);
            doc.Shapes.Add(ellipse);

            var selection = new SelectionState();
            selection.SelectSingle(rect.Id);
            var undo = new UndoRedoManager();
            int historyChanges = 0;
            undo.HistoryChanged += () => historyChanges++;

            var store = new JsonStore(tempDir);
            int refreshCalls = 0;
            var vm = new LayersViewModel(
                () => doc,
                selection,
                undo,
                store,
                new NoOpDialogService(),
                () => refreshCalls++);

            vm.AddLayerAndAssignSelected();

            Assert.Equal(1, historyChanges);
            Assert.Equal(1, refreshCalls);
            Assert.Equal(2, doc.Layers.Count);
            Assert.NotNull(vm.SelectedLayer);
            Assert.Equal(vm.SelectedLayer!.Id, rect.LayerId);
            Assert.Equal(originalLayerId, ellipse.LayerId);

            // A single Undo must revert both the shape assignment and the added layer
            Assert.True(undo.Undo(doc));
            Assert.Single(doc.Layers);
            Assert.Equal(originalLayerId, doc.Layers[0].Id);
            Assert.Equal(originalLayerId, doc.Shapes[0].LayerId);
            Assert.Equal(originalLayerId, doc.Shapes[1].LayerId);
            Assert.False(undo.CanUndo);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void SyncFromDocument_With30Layers_AndSelectionSwitching_FiresZeroRefreshesAndZeroCheckpoints()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"BeamScribe_LayersVmTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var doc = LaserDocument.CreateDefault();
            for (int i = 1; i < 30; i++)
            {
                doc.Layers.Add(new LaserLayer
                {
                    Name = $"Layer {i:00}",
                    Order = i
                });
            }

            var undo = new UndoRedoManager();
            int historyChanges = 0;
            undo.HistoryChanged += () => historyChanges++;

            int refreshCalls = 0;
            int dirtyCalls = 0;
            using var vm = new LayersViewModel(
                () => doc,
                new SelectionState(),
                undo,
                new JsonStore(tempDir),
                new NoOpDialogService(),
                () => refreshCalls++,
                () => dirtyCalls++);

            vm.SyncFromDocument();

            Assert.Equal(30, vm.Layers.Count);
            Assert.Equal(0, refreshCalls);
            Assert.Equal(0, dirtyCalls);
            Assert.Equal(0, historyChanges);

            // Switch SelectedLayer across multiple rows
            vm.SelectedLayer = vm.Layers[10];
            vm.SelectedLayer = vm.Layers[25];
            vm.SelectedLayer = vm.Layers[0];

            Assert.Equal(0, refreshCalls);
            Assert.Equal(0, dirtyCalls);
            Assert.Equal(0, historyChanges);

            // Re-syncing detaches handlers from replaced document layers
            var replacedLayer = doc.Layers[0];
            doc = LaserDocument.CreateDefault();
            vm.SyncFromDocument();

            replacedLayer.SpeedMmPerMin = 1234;
            Assert.Equal(0, refreshCalls);
            Assert.Equal(0, dirtyCalls);
            Assert.Equal(0, historyChanges);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void EditingLayerProperties_PushesPreEditUndoCheckpoints_AndCoalescesNameEdits()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"BeamScribe_LayersVmTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var doc = LaserDocument.CreateDefault();
            doc.Layers.Add(new LaserLayer { Name = "Engrave", Order = 1 });

            var undo = new UndoRedoManager();
            int historyChanges = 0;
            undo.HistoryChanged += () => historyChanges++;

            int refreshCalls = 0;
            int dirtyCalls = 0;
            using var vm = new LayersViewModel(
                () => doc,
                new SelectionState(),
                undo,
                new JsonStore(tempDir),
                new NoOpDialogService(),
                () => refreshCalls++,
                () => dirtyCalls++);

            vm.SyncFromDocument();
            var layer = vm.SelectedLayer!;

            // No-op reassignments fire nothing
            layer.SpeedMmPerMin = layer.SpeedMmPerMin;
            layer.ColorHex = layer.ColorHex;
            layer.Mode = layer.Mode;
            layer.Name = layer.Name;
            Assert.Equal(0, historyChanges);
            Assert.Equal(0, refreshCalls);
            Assert.Equal(0, dirtyCalls);

            // Speed edit pushes 1 pre-edit checkpoint and refreshes canvas once
            double originalSpeed = layer.SpeedMmPerMin;
            layer.SpeedMmPerMin = 950;
            Assert.Equal(1, historyChanges);
            Assert.Equal(1, refreshCalls);

            Assert.True(undo.Undo(doc));
            vm.SyncFromDocument();
            Assert.Equal(originalSpeed, doc.Layers[0].SpeedMmPerMin);

            // Color and Mode edits each push 1 pre-edit checkpoint and refresh once
            historyChanges = 0;
            refreshCalls = 0;
            layer = vm.SelectedLayer!;
            string originalColor = layer.ColorHex;
            string updatedColor = originalColor == "#2563EB" ? "#059669" : "#2563EB";
            layer.ColorHex = updatedColor;
            Assert.Equal(1, historyChanges);
            Assert.Equal(1, refreshCalls);

            LaserOperationMode originalMode = layer.Mode;
            layer.Mode = LaserOperationMode.Fill;
            Assert.Equal(2, historyChanges);
            Assert.Equal(2, refreshCalls);

            Assert.True(undo.Undo(doc));
            Assert.Equal(originalMode, doc.Layers[0].Mode);
            Assert.True(undo.Undo(doc));
            Assert.Equal(originalColor, doc.Layers[0].ColorHex);
            vm.SyncFromDocument();

            // Consecutive Name edits coalesce into 1 checkpoint and mark dirty without rebuilding canvas
            historyChanges = 0;
            refreshCalls = 0;
            dirtyCalls = 0;
            layer = vm.SelectedLayer!;
            string originalName = layer.Name;
            layer.Name = "C";
            layer.Name = "Cu";
            layer.Name = "Cut 3mm";
            Assert.Equal(1, historyChanges);
            Assert.Equal(0, refreshCalls);
            Assert.Equal(3, dirtyCalls);

            // Switching SelectedLayer resets Name coalescing
            vm.SelectedLayer = vm.Layers[1];
            vm.SelectedLayer = vm.Layers[0];
            layer.Name = "Cut 3mm Birch";
            Assert.Equal(2, historyChanges);
            Assert.Equal(0, refreshCalls);

            Assert.True(undo.Undo(doc));
            Assert.Equal("Cut 3mm", doc.Layers[0].Name);
            Assert.True(undo.Undo(doc));
            Assert.Equal(originalName, doc.Layers[0].Name);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void VisibilityAndOutputToggles_RefreshCanvasWithoutPushingUndoCheckpoint()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"BeamScribe_LayersVmTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var doc = LaserDocument.CreateDefault();
            var undo = new UndoRedoManager();
            int historyChanges = 0;
            undo.HistoryChanged += () => historyChanges++;

            int refreshCalls = 0;
            using var vm = new LayersViewModel(
                () => doc,
                new SelectionState(),
                undo,
                new JsonStore(tempDir),
                new NoOpDialogService(),
                () => refreshCalls++);

            vm.SyncFromDocument();
            var layer = vm.SelectedLayer!;

            layer.IsVisible = false;
            layer.IsOutputEnabled = false;

            Assert.Equal(0, historyChanges);
            Assert.False(undo.CanUndo);
            Assert.Equal(2, refreshCalls);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void OpenPresetsLibrary_BatchApply_PushesSingleUndoCheckpointAndSingleRefresh()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"BeamScribe_LayersVmTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var doc = LaserDocument.CreateDefault();
            var undo = new UndoRedoManager();
            int historyChanges = 0;
            undo.HistoryChanged += () => historyChanges++;

            int refreshCalls = 0;
            var dialogs = new NoOpDialogService
            {
                OnShowPresetsDialog = (_, target, onApplied, onBeforeApply) =>
                {
                    var preset = new CuttingPreset
                    {
                        Name = "3mm Birch Fill",
                        Mode = LaserOperationMode.Fill,
                        SpeedMmPerMin = 1500,
                        PowerPercent = 45,
                        Passes = 2,
                        HatchIntervalMm = 0.08,
                        HatchAngleDeg = 45,
                        OverscanMm = 3.0,
                        KerfOffsetMm = 0.1,
                        DashLengthMm = 4.0,
                        DashGapMm = 1.5,
                        AirAssistMode = AirAssistMode.M8Flood
                    };

                    onBeforeApply?.Invoke();
                    preset.ApplyTo(target!);
                    onApplied();
                }
            };

            using var vm = new LayersViewModel(
                () => doc,
                new SelectionState(),
                undo,
                new JsonStore(tempDir),
                dialogs,
                () => refreshCalls++);

            vm.SyncFromDocument();
            double originalSpeed = vm.SelectedLayer!.SpeedMmPerMin;
            LaserOperationMode originalMode = vm.SelectedLayer.Mode;

            vm.OpenPresetsLibraryCommand.Execute(null);

            Assert.Equal(1, historyChanges);
            Assert.Equal(1, refreshCalls);
            Assert.Equal(1500, doc.Layers[0].SpeedMmPerMin);
            Assert.Equal(LaserOperationMode.Fill, doc.Layers[0].Mode);

            // Single undo restores all preset-modified fields
            Assert.True(undo.Undo(doc));
            Assert.Equal(originalSpeed, doc.Layers[0].SpeedMmPerMin);
            Assert.Equal(originalMode, doc.Layers[0].Mode);
            Assert.False(undo.CanUndo);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void Dispose_DetachesTrackedLayerHandlers()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"BeamScribe_LayersVmTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var doc = LaserDocument.CreateDefault();
            var undo = new UndoRedoManager();
            int historyChanges = 0;
            undo.HistoryChanged += () => historyChanges++;

            int refreshCalls = 0;
            int dirtyCalls = 0;
            var vm = new LayersViewModel(
                () => doc,
                new SelectionState(),
                undo,
                new JsonStore(tempDir),
                new NoOpDialogService(),
                () => refreshCalls++,
                () => dirtyCalls++);

            vm.SyncFromDocument();
            vm.Dispose();

            doc.Layers[0].SpeedMmPerMin = 1200;
            doc.Layers[0].Name = "After Dispose";
            doc.Layers[0].IsVisible = false;

            Assert.Equal(0, historyChanges);
            Assert.Equal(0, refreshCalls);
            Assert.Equal(0, dirtyCalls);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
