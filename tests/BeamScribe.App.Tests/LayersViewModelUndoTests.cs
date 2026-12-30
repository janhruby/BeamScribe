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
        public void ShowPresetsDialog(JsonStore store, LaserLayer? targetLayer, Action onApplied, Action? onBeforeApply = null) { }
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
}
