using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;

namespace BeamScribe.App.Tests;

public class DialogViewModelFileCommandsTests
{
    private sealed class FakeDialogService : IDialogService
    {
        public string? OpenFileResult { get; set; }
        public string? SaveFileResult { get; set; }
        public string? LastOpenFilter { get; private set; }
        public string? LastSaveFilter { get; private set; }
        public string? LastSaveDefaultExt { get; private set; }
        public string? LastSaveFileName { get; private set; }
        public int OpenFileCallCount { get; private set; }
        public int SaveFileCallCount { get; private set; }
        public int ShowInfoCallCount { get; private set; }
        public string? LastInfoMessage { get; private set; }
        public string? LastInfoTitle { get; private set; }
        public int ShowErrorCallCount { get; private set; }
        public string? LastErrorMessage { get; private set; }
        public string? LastErrorTitle { get; private set; }
        public CustomGCodeImportChoice CustomGCodeImportResult { get; set; } = CustomGCodeImportChoice.AcceptCustomGCode;
        public List<IReadOnlyList<ImportedProfileCustomGCode>> CustomGCodeImportCalls { get; } = [];

        public void ShowInfo(string message, string title)
        {
            ShowInfoCallCount++;
            LastInfoMessage = message;
            LastInfoTitle = title;
        }
        public void ShowError(string message, string title)
        {
            ShowErrorCallCount++;
            LastErrorMessage = message;
            LastErrorTitle = title;
        }
        public bool ConfirmInfo(string message, string title) => true;
        public bool ConfirmWarning(string message, string title) => true;
        public UnsavedChangesChoice ConfirmUnsavedChanges(string documentName, string actionDescription) => UnsavedChangesChoice.DontSave;
        public CustomGCodeImportChoice ConfirmImportedCustomGCode(IReadOnlyList<ImportedProfileCustomGCode> profilesWithCustomGCode)
        {
            CustomGCodeImportCalls.Add(profilesWithCustomGCode);
            return CustomGCodeImportResult;
        }
        public bool ShowPreBurnConfirmation(PreBurnSummary summary) => true;

        public string? OpenFile(string filter)
        {
            OpenFileCallCount++;
            LastOpenFilter = filter;
            return OpenFileResult;
        }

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
        public void ShowPresetsDialog(LaserLayer? targetLayer, Action onApplied, Action? onBeforeApply = null) { }
        public MachineProfile? ShowMachineSettingsDialog(Guid? activeProfileId) => null;
        public void ShowGCodePreview(ToolpathJob job, MachineProfile machine, IEnumerable<LaserLayer> layers, IReadOnlyList<string> gcode) { }
        public bool ShowImportValidationDialog(string fileName, ImportResult result) => true;
        public void ShowAboutDialog(AboutDialogInfo info, Action? onCheckForUpdates = null) { }
    }

    private static string CreateTempDirectory()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"BeamScribe_DialogVmTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void MachineSettings_ImportJsonCommand_WhenConfirmed_AddsProfilesWithNewIds()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            string importPath = Path.Combine(tempDir, "import_profiles.json");
            Guid originalId = Guid.NewGuid();
            JsonStore.ExportMachineProfiles(importPath,
            [
                new MachineProfile { Id = originalId, Name = "Imported Laser", WorkAreaWidthMm = 500, WorkAreaHeightMm = 300 }
            ]);

            var dialogs = new FakeDialogService { OpenFileResult = importPath };
            var vm = new MachineSettingsViewModel(store, null, dialogs);
            int initialCount = vm.Profiles.Count;

            vm.ImportJsonCommand.Execute(null);

            Assert.Equal(1, dialogs.OpenFileCallCount);
            Assert.Equal("JSON Files (*.json)|*.json", dialogs.LastOpenFilter);
            Assert.Equal(initialCount + 1, vm.Profiles.Count);
            var imported = Assert.Single(vm.Profiles, p => p.Name == "Imported Laser");
            Assert.NotEqual(originalId, imported.Id);
            Assert.Equal(500, imported.WorkAreaWidthMm);
            Assert.Equal(300, imported.WorkAreaHeightMm);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void MachineSettings_ImportJsonCommand_WhenCanceled_LeavesProfilesUnchanged()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            var dialogs = new FakeDialogService { OpenFileResult = null };
            var vm = new MachineSettingsViewModel(store, null, dialogs);
            int initialCount = vm.Profiles.Count;

            vm.ImportJsonCommand.Execute(null);

            Assert.Equal(1, dialogs.OpenFileCallCount);
            Assert.Equal("JSON Files (*.json)|*.json", dialogs.LastOpenFilter);
            Assert.Equal(initialCount, vm.Profiles.Count);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void MachineSettings_ExportJsonCommand_WhenConfirmed_WritesProfilesToSelectedPath()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            string exportPath = Path.Combine(tempDir, "exported_profiles.json");
            var dialogs = new FakeDialogService { SaveFileResult = exportPath };
            var vm = new MachineSettingsViewModel(store, null, dialogs);

            vm.ExportJsonCommand.Execute(null);

            Assert.Equal(1, dialogs.SaveFileCallCount);
            Assert.Equal("JSON Files (*.json)|*.json", dialogs.LastSaveFilter);
            Assert.Equal(".json", dialogs.LastSaveDefaultExt);
            Assert.Equal("machine_profiles.json", dialogs.LastSaveFileName);
            Assert.True(File.Exists(exportPath));
            var roundTripped = JsonStore.ImportMachineProfiles(exportPath);
            Assert.Equal(vm.Profiles.Count, roundTripped.Count);
            Assert.Equal(vm.Profiles[0].Name, roundTripped[0].Name);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void MachineSettings_ExportJsonCommand_WhenCanceled_DoesNotWriteExportFile()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            string exportPath = Path.Combine(tempDir, "should_not_exist.json");
            var dialogs = new FakeDialogService { SaveFileResult = null };
            var vm = new MachineSettingsViewModel(store, null, dialogs);

            vm.ExportJsonCommand.Execute(null);

            Assert.Equal(1, dialogs.SaveFileCallCount);
            Assert.False(File.Exists(exportPath));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Presets_ImportJsonCommand_WhenConfirmed_AddsPresetsRefreshesFilterAndSavesStore()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            string importPath = Path.Combine(tempDir, "import_presets.json");
            Guid originalId = Guid.NewGuid();
            JsonStore.ExportPresets(importPath,
            [
                new CuttingPreset { Id = originalId, Name = "Walnut 4mm - Cut", Material = "Walnut", SpeedMmPerMin = 400, PowerPercent = 90 }
            ]);

            var dialogs = new FakeDialogService { OpenFileResult = importPath };
            var vm = new PresetsViewModel(store, targetLayer: null, onLayerUpdated: null, dialogs);
            int initialCount = vm.Presets.Count;
            vm.SearchText = "Walnut";
            Assert.Empty(vm.FilteredPresets);

            vm.ImportJsonCommand.Execute(null);

            Assert.Equal(1, dialogs.OpenFileCallCount);
            Assert.Equal("JSON Files (*.json)|*.json", dialogs.LastOpenFilter);
            Assert.Equal(initialCount + 1, vm.Presets.Count);
            var imported = Assert.Single(vm.FilteredPresets);
            Assert.Equal("Walnut 4mm - Cut", imported.Name);
            Assert.NotEqual(originalId, imported.Id);

            var persisted = store.LoadCuttingPresets();
            Assert.Equal(initialCount + 1, persisted.Count);
            Assert.Contains(persisted, p => p.Name == "Walnut 4mm - Cut");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Presets_ImportJsonCommand_WhenCanceled_LeavesPresetsAndStoreUnchanged()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            var dialogs = new FakeDialogService { OpenFileResult = null };
            var vm = new PresetsViewModel(store, targetLayer: null, onLayerUpdated: null, dialogs);
            int initialCount = vm.Presets.Count;

            vm.ImportJsonCommand.Execute(null);

            Assert.Equal(1, dialogs.OpenFileCallCount);
            Assert.Equal("JSON Files (*.json)|*.json", dialogs.LastOpenFilter);
            Assert.Equal(initialCount, vm.Presets.Count);
            Assert.Equal(initialCount, vm.FilteredPresets.Count);
            Assert.Equal(initialCount, store.LoadCuttingPresets().Count);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Presets_ExportJsonCommand_WhenConfirmed_WritesPresetsToSelectedPath()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            string exportPath = Path.Combine(tempDir, "exported_presets.json");
            var dialogs = new FakeDialogService { SaveFileResult = exportPath };
            var vm = new PresetsViewModel(store, targetLayer: null, onLayerUpdated: null, dialogs);

            vm.ExportJsonCommand.Execute(null);

            Assert.Equal(1, dialogs.SaveFileCallCount);
            Assert.Equal("JSON Files (*.json)|*.json", dialogs.LastSaveFilter);
            Assert.Equal(".json", dialogs.LastSaveDefaultExt);
            Assert.Equal("cutting_presets.json", dialogs.LastSaveFileName);
            Assert.True(File.Exists(exportPath));
            var roundTripped = JsonStore.ImportPresets(exportPath);
            Assert.Equal(vm.Presets.Count, roundTripped.Count);
            Assert.Equal(vm.Presets.Select(p => p.Name), roundTripped.Select(p => p.Name));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Presets_ExportJsonCommand_WhenCanceled_DoesNotWriteExportFile()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            string exportPath = Path.Combine(tempDir, "should_not_exist_presets.json");
            var dialogs = new FakeDialogService { SaveFileResult = null };
            var vm = new PresetsViewModel(store, targetLayer: null, onLayerUpdated: null, dialogs);

            vm.ExportJsonCommand.Execute(null);

            Assert.Equal(1, dialogs.SaveFileCallCount);
            Assert.False(File.Exists(exportPath));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void MachineSettings_ImportJsonCommand_WhenMalformedOrMissingOrNullList_HandlesSafelyWithoutCrashing()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);

            // Malformed JSON -> shows error dialog
            string badPath = Path.Combine(tempDir, "bad.json");
            File.WriteAllText(badPath, "{ invalid json !!!");
            var dialogs = new FakeDialogService { OpenFileResult = badPath };
            var vm = new MachineSettingsViewModel(store, null, dialogs);
            int initialCount = vm.Profiles.Count;

            vm.ImportJsonCommand.Execute(null);

            Assert.Equal(1, dialogs.ShowErrorCallCount);
            Assert.Equal("Import Error", dialogs.LastErrorTitle);
            Assert.Equal(initialCount, vm.Profiles.Count);

            // Missing file -> catches IOException and shows error dialog
            dialogs.OpenFileResult = Path.Combine(tempDir, "does_not_exist.json");
            vm.ImportJsonCommand.Execute(null);

            Assert.Equal(2, dialogs.ShowErrorCallCount);
            Assert.Equal(initialCount, vm.Profiles.Count);

            // [null] JSON -> safely drops null entries without crashing or erroring
            string nullPath = Path.Combine(tempDir, "null_profiles.json");
            File.WriteAllText(nullPath, "[null]");
            dialogs.OpenFileResult = nullPath;
            vm.ImportJsonCommand.Execute(null);

            Assert.Equal(2, dialogs.ShowErrorCallCount);
            Assert.Equal(initialCount, vm.Profiles.Count);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Presets_ImportJsonCommand_WhenMalformedOrMissingOrNullList_HandlesSafelyWithoutCrashing()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);

            // Malformed JSON -> shows error dialog
            string badPath = Path.Combine(tempDir, "bad_presets.json");
            File.WriteAllText(badPath, "{ invalid json !!!");
            var dialogs = new FakeDialogService { OpenFileResult = badPath };
            var vm = new PresetsViewModel(store, targetLayer: null, onLayerUpdated: null, dialogs);
            int initialCount = vm.Presets.Count;

            vm.ImportJsonCommand.Execute(null);

            Assert.Equal(1, dialogs.ShowErrorCallCount);
            Assert.Equal("Import Error", dialogs.LastErrorTitle);
            Assert.Equal(initialCount, vm.Presets.Count);

            // Missing file -> catches IOException and shows error dialog
            dialogs.OpenFileResult = Path.Combine(tempDir, "missing_presets.json");
            vm.ImportJsonCommand.Execute(null);

            Assert.Equal(2, dialogs.ShowErrorCallCount);
            Assert.Equal(initialCount, vm.Presets.Count);

            // [null] JSON -> safely drops null entries without crashing
            string nullPath = Path.Combine(tempDir, "null_presets.json");
            File.WriteAllText(nullPath, "[null]");
            dialogs.OpenFileResult = nullPath;
            vm.ImportJsonCommand.Execute(null);

            Assert.Equal(2, dialogs.ShowErrorCallCount);
            Assert.Equal(initialCount, vm.Presets.Count);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void MachineSettings_ImportJsonCommand_NonDefaultCustomGCode_PromptsAndRespectsAcceptResetAndCancel()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            string importPath = Path.Combine(tempDir, "custom_gcode_profiles.json");
            File.WriteAllText(importPath, """
                [
                  {
                    "Name": "Air Assist Laser",
                    "WorkAreaWidthMm": 400,
                    "WorkAreaHeightMm": 400,
                    "JobStartGCode": "G21\n$32=0\nM8",
                    "JobEndGCode": "M9\nM3 S1000\nM2"
                  }
                ]
                """);

            // Cancel aborts import without adding profile
            var dialogs = new FakeDialogService
            {
                OpenFileResult = importPath,
                CustomGCodeImportResult = CustomGCodeImportChoice.Cancel
            };
            var vm = new MachineSettingsViewModel(store, null, dialogs);
            int initialCount = vm.Profiles.Count;

            vm.ImportJsonCommand.Execute(null);

            Assert.Single(dialogs.CustomGCodeImportCalls);
            var promptedProfile = Assert.Single(dialogs.CustomGCodeImportCalls[0]);
            Assert.Equal("Air Assist Laser", promptedProfile.ProfileName);
            Assert.Equal("G21\nM8", promptedProfile.JobStartGCode);
            Assert.Equal("M9\nM2", promptedProfile.JobEndGCode);
            Assert.Equal(initialCount, vm.Profiles.Count);

            // ResetToDefaults imports profile with safe default JobStartGCode and JobEndGCode
            dialogs.CustomGCodeImportResult = CustomGCodeImportChoice.ResetToDefaults;
            vm.ImportJsonCommand.Execute(null);

            Assert.Equal(2, dialogs.CustomGCodeImportCalls.Count);
            Assert.Equal(initialCount + 1, vm.Profiles.Count);
            var resetProfile = vm.Profiles[^1];
            Assert.Equal(MachineProfileLimits.DefaultJobStartGCode, resetProfile.JobStartGCode);
            Assert.Equal(MachineProfileLimits.DefaultJobEndGCode, resetProfile.JobEndGCode);

            // AcceptCustomGCode imports profile with sanitized benign custom G-code
            dialogs.CustomGCodeImportResult = CustomGCodeImportChoice.AcceptCustomGCode;
            vm.ImportJsonCommand.Execute(null);

            Assert.Equal(3, dialogs.CustomGCodeImportCalls.Count);
            Assert.Equal(initialCount + 2, vm.Profiles.Count);
            var acceptedProfile = vm.Profiles[^1];
            Assert.Equal("G21\nM8", acceptedProfile.JobStartGCode);
            Assert.Equal("M9\nM2", acceptedProfile.JobEndGCode);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void MachineSettings_ImportJsonCommand_StripsWebhooksAndShowsInfoNotice()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            string webhookImportPath = Path.Combine(tempDir, "webhook_profiles.json");
            JsonStore.ExportMachineProfiles(webhookImportPath,
            [
                new MachineProfile
                {
                    Name = "Shared Community Laser",
                    EnableJobWebhooks = true,
                    JobWebhookUrl = "http://192.168.1.50:8123/api/webhook/{event}",
                    AbortJobOnStartWebhookFailure = false
                }
            ]);

            var dialogs = new FakeDialogService { OpenFileResult = webhookImportPath };
            var vm = new MachineSettingsViewModel(store, null, dialogs);

            vm.ImportJsonCommand.Execute(null);

            var imported = Assert.Single(vm.Profiles, p => p.Name == "Shared Community Laser");
            Assert.False(imported.EnableJobWebhooks);
            Assert.Equal(string.Empty, imported.JobWebhookUrl);
            Assert.True(imported.AbortJobOnStartWebhookFailure);
            Assert.Equal(1, dialogs.ShowInfoCallCount);
            Assert.Equal("Webhooks Disabled on Import", dialogs.LastInfoTitle);
            Assert.Contains("1 imported profile", dialogs.LastInfoMessage);

            // Clean profile without webhooks does not trigger info notice
            string cleanImportPath = Path.Combine(tempDir, "clean_profiles.json");
            JsonStore.ExportMachineProfiles(cleanImportPath,
            [
                new MachineProfile { Name = "Clean Laser" }
            ]);
            dialogs.OpenFileResult = cleanImportPath;

            vm.ImportJsonCommand.Execute(null);

            Assert.Equal(1, dialogs.ShowInfoCallCount);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
