using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;

using BeamScribe.App.Tests.TestFakes;

namespace BeamScribe.App.Tests;

public class SafetyConfirmationAndDirtyStateTests
{
    private static readonly XNamespace WpfNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

    private sealed class RecordingDialogService : IDialogService
    {
        public bool ConfirmWarningResult { get; set; }
        public UnsavedChangesChoice UnsavedChangesResult { get; set; } = UnsavedChangesChoice.Cancel;
        public bool PreBurnResult { get; set; }
        public string? OpenFileResult { get; set; }
        public string? SaveFileResult { get; set; }

        public List<(string Message, string Title)> WarningCalls { get; } = [];
        public List<(string DocumentName, string ActionDescription)> UnsavedChangesCalls { get; } = [];
        public List<PreBurnSummary> PreBurnCalls { get; } = [];
        public List<(string Message, string Title)> InfoCalls { get; } = [];
        public List<(string Message, string Title)> ErrorCalls { get; } = [];
        public int OpenFileCalls { get; private set; }
        public int SaveFileCalls { get; private set; }

        public void ShowInfo(string message, string title) => InfoCalls.Add((message, title));
        public void ShowError(string message, string title) => ErrorCalls.Add((message, title));
        public bool ConfirmInfo(string message, string title) => true;

        public bool ConfirmWarning(string message, string title)
        {
            WarningCalls.Add((message, title));
            return ConfirmWarningResult;
        }

        public UnsavedChangesChoice ConfirmUnsavedChanges(string documentName, string actionDescription)
        {
            UnsavedChangesCalls.Add((documentName, actionDescription));
            return UnsavedChangesResult;
        }

        public CustomGCodeImportChoice ConfirmImportedCustomGCode(IReadOnlyList<ImportedProfileCustomGCode> profilesWithCustomGCode) =>
            CustomGCodeImportChoice.AcceptCustomGCode;

        public bool ShowPreBurnConfirmation(PreBurnSummary summary)
        {
            PreBurnCalls.Add(summary);
            return PreBurnResult;
        }

        public string? OpenFile(string filter)
        {
            OpenFileCalls++;
            return OpenFileResult;
        }

        public string? SaveFile(string filter, string defaultExt, string fileName)
        {
            SaveFileCalls++;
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

    private sealed class StubUpdateService : IAppUpdateService
    {
        public string CurrentVersion => "0.0.0-test";
        public string RepositoryUrl => "https://github.com/janhruby/BeamScribe";
        public bool IsInstalled => false;

        public Task<AppUpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
            => Task.FromResult(new AppUpdateCheckResult(AppUpdateStatus.NotInstalled));

        public Task DownloadAndApplyUpdateAsync(Action<int>? onProgress = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private static string CreateTempDirectory()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"BeamScribe_SafetyTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static LaserDocument CreateDocumentWithRectangle()
    {
        var doc = LaserDocument.CreateDefault();
        doc.Shapes.Add(new RectangleShape
        {
            Name = "Cut Box",
            LayerId = doc.Layers[0].Id,
            LocalWidth = 40,
            LocalHeight = 25,
            Transform = Matrix2D.CreateTranslation(10, 15)
        });
        return doc;
    }

    [Fact]
    public async Task MainViewModel_DirtyStateTracksEdits_AndClearsOnSaveLoadAndNew()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            var dialogs = new RecordingDialogService();
            string savePath = Path.Combine(tempDir, "design.bsproj");

            using var vm = MainViewModelTestHarness.CreateMainViewModel(dialogs, store, new StubUpdateService());

            Assert.False(vm.IsDirty);
            Assert.Equal("BeamScribe - Untitled", vm.WindowTitle);

            // OriginMode change marks dirty
            vm.OriginMode = vm.OriginMode == OriginMode.AbsoluteCoords
                ? OriginMode.UserOrigin
                : OriginMode.AbsoluteCoords;
            Assert.True(vm.IsDirty);
            Assert.Equal("BeamScribe - Untitled *", vm.WindowTitle);

            // Canceled Save As keeps dirty state
            dialogs.SaveFileResult = null;
            await vm.SaveProjectCommand.ExecuteAsync(null);
            Assert.True(vm.IsDirty);
            Assert.Equal("BeamScribe - Untitled *", vm.WindowTitle);

            // Successful Save clears dirty state and updates title
            dialogs.SaveFileResult = savePath;
            await vm.SaveProjectCommand.ExecuteAsync(null);
            Assert.False(vm.IsDirty);
            Assert.Equal("BeamScribe - design.bsproj", vm.WindowTitle);
            Assert.True(File.Exists(savePath));

            // JobAnchor change marks dirty
            vm.JobAnchor = AnchorPoint.Center;
            Assert.True(vm.IsDirty);
            Assert.Equal("BeamScribe - design.bsproj *", vm.WindowTitle);

            // Save again clears dirty state
            await vm.SaveProjectCommand.ExecuteAsync(null);
            Assert.False(vm.IsDirty);
            Assert.Equal("BeamScribe - design.bsproj", vm.WindowTitle);

            // Undo checkpoint marks dirty
            vm.UndoRedo.PushCheckpoint("Add Shape", vm.Document);
            Assert.True(vm.IsDirty);
            Assert.Equal("BeamScribe - design.bsproj *", vm.WindowTitle);

            // NewProject (Don't Save) resets to clean Untitled
            dialogs.UnsavedChangesResult = UnsavedChangesChoice.DontSave;
            await vm.NewProjectCommand.ExecuteAsync(null);
            Assert.False(vm.IsDirty);
            Assert.Equal("BeamScribe - Untitled", vm.WindowTitle);

            // Layer edit marks dirty
            vm.Layers.AddLayerCommand.Execute(null);
            Assert.True(vm.IsDirty);
            Assert.Equal("BeamScribe - Untitled *", vm.WindowTitle);

            // OpenProject (Don't Save) loads file and clears dirty state
            dialogs.UnsavedChangesResult = UnsavedChangesChoice.DontSave;
            dialogs.OpenFileResult = savePath;
            await vm.OpenProjectCommand.ExecuteAsync(null);
            Assert.False(vm.IsDirty);
            Assert.Equal("BeamScribe - design.bsproj", vm.WindowTitle);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task MainViewModel_NewProject_CancelPreservesDocumentAndUndoHistory()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            var dialogs = new RecordingDialogService { UnsavedChangesResult = UnsavedChangesChoice.Cancel };

            using var vm = MainViewModelTestHarness.CreateMainViewModel(dialogs, store, new StubUpdateService());
            var originalDoc = vm.Document;
            vm.UndoRedo.PushCheckpoint("Add Rect", vm.Document);
            vm.Document.Shapes.Add(new RectangleShape
            {
                LayerId = vm.Document.Layers[0].Id,
                LocalWidth = 20,
                LocalHeight = 10
            });

            Assert.True(vm.IsDirty);
            Assert.True(vm.UndoRedo.CanUndo);

            await vm.NewProjectCommand.ExecuteAsync(null);

            Assert.Single(dialogs.UnsavedChangesCalls);
            Assert.Equal("Untitled", dialogs.UnsavedChangesCalls[0].DocumentName);
            Assert.Same(originalDoc, vm.Document);
            Assert.Single(vm.Document.Shapes);
            Assert.True(vm.UndoRedo.CanUndo);
            Assert.True(vm.IsDirty);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task MainViewModel_OpenProject_CancelAbortsBeforeOpenDialog_AndSavePersistsFirst()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            var dialogs = new RecordingDialogService { UnsavedChangesResult = UnsavedChangesChoice.Cancel };
            string existingPath = Path.Combine(tempDir, "other.bsproj");
            await File.WriteAllTextAsync(existingPath, CreateDocumentWithRectangle().SerializeToJson(), TestContext.Current.CancellationToken);

            using var vm = MainViewModelTestHarness.CreateMainViewModel(dialogs, store, new StubUpdateService());
            var originalDoc = vm.Document;
            vm.UndoRedo.PushCheckpoint("Edit", vm.Document);
            dialogs.OpenFileResult = existingPath;

            // Cancel aborts before OpenFile is even shown
            await vm.OpenProjectCommand.ExecuteAsync(null);
            Assert.Single(dialogs.UnsavedChangesCalls);
            Assert.Equal(0, dialogs.OpenFileCalls);
            Assert.Same(originalDoc, vm.Document);
            Assert.True(vm.UndoRedo.CanUndo);

            // Save choice saves first, then opens the other project
            string savedPath = Path.Combine(tempDir, "saved_before_open.bsproj");
            dialogs.UnsavedChangesResult = UnsavedChangesChoice.Save;
            dialogs.SaveFileResult = savedPath;
            await vm.OpenProjectCommand.ExecuteAsync(null);

            Assert.Equal(2, dialogs.UnsavedChangesCalls.Count);
            Assert.Equal(1, dialogs.SaveFileCalls);
            Assert.Equal(1, dialogs.OpenFileCalls);
            Assert.True(File.Exists(savedPath));
            Assert.Equal(existingPath, vm.CurrentProjectPath);
            Assert.False(vm.IsDirty);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task MainViewModel_ConfirmCloseAsync_HandlesCleanCancelDontSaveAndSave()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            var dialogs = new RecordingDialogService();
            using var vm = MainViewModelTestHarness.CreateMainViewModel(dialogs, store, new StubUpdateService());

            // Clean document closes immediately with no prompt
            Assert.True(await vm.ConfirmCloseAsync());
            Assert.Empty(dialogs.UnsavedChangesCalls);

            // Make dirty
            vm.MarkDocumentDirty();
            Assert.True(vm.IsDirty);

            // Cancel blocks close
            dialogs.UnsavedChangesResult = UnsavedChangesChoice.Cancel;
            Assert.False(await vm.ConfirmCloseAsync());
            Assert.Single(dialogs.UnsavedChangesCalls);
            Assert.True(vm.IsDirty);

            // Save choice with canceled SaveFileDialog blocks close
            dialogs.UnsavedChangesResult = UnsavedChangesChoice.Save;
            dialogs.SaveFileResult = null;
            Assert.False(await vm.ConfirmCloseAsync());
            Assert.True(vm.IsDirty);

            // Save choice with valid path saves and allows close
            string closeSavePath = Path.Combine(tempDir, "close_save.bsproj");
            dialogs.SaveFileResult = closeSavePath;
            Assert.True(await vm.ConfirmCloseAsync());
            Assert.False(vm.IsDirty);
            Assert.True(File.Exists(closeSavePath));

            // Dirty again -> Don't Save allows close without saving
            vm.MarkDocumentDirty();
            dialogs.UnsavedChangesResult = UnsavedChangesChoice.DontSave;
            Assert.True(await vm.ConfirmCloseAsync());
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void PresetsViewModel_DeletePreset_PromptsWithItemName_AndRespectsCancelOrConfirm()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            var dialogs = new RecordingDialogService { ConfirmWarningResult = false };
            var vm = new PresetsViewModel(store, targetLayer: null, onLayerUpdated: null, dialogs);

            Assert.NotEmpty(vm.Presets);
            var target = vm.SelectedPreset!;
            string expectedName = target.Name;
            int initialCount = vm.Presets.Count;

            // Canceling leaves list intact
            vm.DeletePresetCommand.Execute(null);
            Assert.Single(dialogs.WarningCalls);
            Assert.Contains(expectedName, dialogs.WarningCalls[0].Message, StringComparison.Ordinal);
            Assert.Equal(initialCount, vm.Presets.Count);
            Assert.Contains(target, vm.Presets);

            // Confirming removes preset
            dialogs.ConfirmWarningResult = true;
            vm.DeletePresetCommand.Execute(null);
            Assert.Equal(2, dialogs.WarningCalls.Count);
            Assert.Equal(initialCount - 1, vm.Presets.Count);
            Assert.DoesNotContain(target, vm.Presets);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void MachineSettingsViewModel_DeleteProfile_PromptsWithItemName_AndRespectsCancelOrConfirm()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            var dialogs = new RecordingDialogService { ConfirmWarningResult = false };
            var vm = new MachineSettingsViewModel(store, activeProfileId: null, dialogs);

            // Add a second profile so deletion is permitted
            vm.NewProfileCommand.Execute(null);
            var target = vm.SelectedProfile!;
            target.Name = "Workshop CO2 60W";
            int initialCount = vm.Profiles.Count;
            Assert.True(initialCount >= 2);

            // Canceling leaves list intact
            vm.DeleteProfileCommand.Execute(null);
            Assert.Single(dialogs.WarningCalls);
            Assert.Contains("Workshop CO2 60W", dialogs.WarningCalls[0].Message, StringComparison.Ordinal);
            Assert.Equal(initialCount, vm.Profiles.Count);
            Assert.Contains(target, vm.Profiles);

            // Confirming removes profile
            dialogs.ConfirmWarningResult = true;
            vm.DeleteProfileCommand.Execute(null);
            Assert.Equal(2, dialogs.WarningCalls.Count);
            Assert.Equal(initialCount - 1, vm.Profiles.Count);
            Assert.DoesNotContain(target, vm.Profiles);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task MachineControlViewModel_StartJobAsync_AlwaysShowsPreBurnSummary_AndCancelResetsToReady()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var doc = CreateDocumentWithRectangle();
            doc.OriginMode = OriginMode.CurrentPosition;
            doc.JobAnchor = AnchorPoint.BottomLeft;
            var machine = new MachineProfile
            {
                Name = "Test Diode 10W",
                MaxSValue = 1000,
                HomeBeforeStart = false
            };
            var store = new JsonStore(tempDir);
            var settings = store.LoadSettings();
            var dialogs = new RecordingDialogService { PreBurnResult = false };

            using var vm = MainViewModelTestHarness.CreateMachineControlViewModel(
                () => doc,
                () => machine,
                settings,
                store,
                dialogs);

            await vm.ToggleConnectCommand.ExecuteAsync(null);
            Assert.True(vm.IsConnected);

            // Zero toolpath warnings still opens pre-burn safety dialog
            await vm.StartJobCommand.ExecuteAsync(null);

            Assert.Single(dialogs.PreBurnCalls);
            var summary = dialogs.PreBurnCalls[0];
            Assert.Equal("Test Diode 10W", summary.MachineProfileName);
            Assert.Equal(vm.SelectedPort, summary.PortName);
            Assert.Equal(OriginMode.CurrentPosition, summary.OriginMode);
            Assert.Equal(AnchorPoint.BottomLeft, summary.JobAnchor);
            Assert.Empty(summary.Warnings);
            Assert.True(summary.PeakPowerS > 0);
            Assert.True(summary.PeakPowerPercent > 0);
            Assert.Equal("Ready", vm.JobProgressText);
            Assert.False(vm.IsJobRunning);

            // Confirming streams the job to the virtual GRBL simulator and completes
            dialogs.PreBurnResult = true;
            await vm.StartJobCommand.ExecuteAsync(null);
            Assert.Equal(2, dialogs.PreBurnCalls.Count);
            Assert.Equal("Job complete", vm.JobProgressText);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task MachineControlViewModel_ActuationGuards_PromptOnHomeFrameAndFireOn_NeverOnFireOffStopOrPause()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var doc = CreateDocumentWithRectangle();
            var machine = new MachineProfile
            {
                Name = "Bench Laser",
                FirePowerPercent = 2.0,
                FramePowerPercent = 1.0,
                HomeBeforeStart = false
            };
            var store = new JsonStore(tempDir);
            var settings = store.LoadSettings();
            var dialogs = new RecordingDialogService { ConfirmWarningResult = false };

            using var vm = MainViewModelTestHarness.CreateMachineControlViewModel(
                () => doc,
                () => machine,
                settings,
                store,
                dialogs);

            await vm.ToggleConnectCommand.ExecuteAsync(null);
            Assert.True(vm.IsConnected);

            // Home ($H) prompts before sending GRBL command
            await vm.HomeCommand.ExecuteAsync(null);
            Assert.Single(dialogs.WarningCalls);
            Assert.Contains("Bench Laser", dialogs.WarningCalls[0].Message, StringComparison.Ordinal);

            // Frame Bounds prompts before sending GRBL command; cancel resets JobProgressText to Ready
            await vm.RunFrameCommand.ExecuteAsync(null);
            Assert.Equal(2, dialogs.WarningCalls.Count);
            Assert.Equal("Ready", vm.JobProgressText);

            // Fire Laser ON prompts and resets IsLaserFiring = false when canceled
            vm.IsLaserFiring = true;
            await vm.ToggleFireLaserCommand.ExecuteAsync(null);
            Assert.Equal(3, dialogs.WarningCalls.Count);
            Assert.False(vm.IsLaserFiring);

            // Fire Laser ON confirmed keeps IsLaserFiring = true
            dialogs.ConfirmWarningResult = true;
            vm.IsLaserFiring = true;
            await vm.ToggleFireLaserCommand.ExecuteAsync(null);
            Assert.Equal(4, dialogs.WarningCalls.Count);
            Assert.True(vm.IsLaserFiring);

            // Fire Laser OFF runs immediately with NO prompt
            vm.IsLaserFiring = false;
            await vm.ToggleFireLaserCommand.ExecuteAsync(null);
            Assert.Equal(4, dialogs.WarningCalls.Count);
            Assert.False(vm.IsLaserFiring);

            // Pause/Resume and Emergency Stop run immediately with NO prompt
            vm.PauseResumeJobCommand.Execute(null);
            Assert.True(vm.IsJobPaused);
            vm.PauseResumeJobCommand.Execute(null);
            Assert.False(vm.IsJobPaused);
            await vm.EmergencyStopCommand.ExecuteAsync(null);
            Assert.Equal("E-STOP", vm.JobProgressText);
            Assert.Equal(4, dialogs.WarningCalls.Count);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void PreBurnConfirmationViewModel_FormatsSummary()
    {
        var summary = new PreBurnSummary(
            MachineProfileName: "Diode 20W",
            PortName: "COM4",
            OriginMode: OriginMode.AbsoluteCoords,
            JobAnchor: AnchorPoint.BottomLeft,
            JobBoundsMm: new Rect2D(10, 20, 100, 50),
            PeakPowerPercent: 85.0,
            PeakPowerS: 850,
            MaxSValue: 1000,
            MoveCount: 120,
            EstimatedDuration: TimeSpan.FromSeconds(75),
            WillHomeBeforeStart: true,
            Warnings: ["Shape extends near bed edge."]);

        var vm = new PreBurnConfirmationViewModel(summary);

        Assert.Equal("Diode 20W", vm.MachineProfileText);
        Assert.Equal("COM4", vm.PortText);
        Assert.Equal("AbsoluteCoords", vm.OriginModeText);
        Assert.Equal("BottomLeft", vm.JobAnchorText);
        Assert.Contains("100.0 × 50.0 mm", vm.BoundsText, StringComparison.Ordinal);
        Assert.Equal("85% (S850 / S1000)", vm.PeakPowerText);
        Assert.True(vm.HasWarnings);
        Assert.False(vm.HasNoWarnings);
        Assert.Single(vm.Warnings);
        Assert.False(vm.HasCustomGCode);
    }

    [Fact]
    public async Task MachineControlViewModel_StartJobAsync_WithNonDefaultCustomGCode_SurfacesLinesAndWarningInPreBurnSummary()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var doc = CreateDocumentWithRectangle();
            var machine = new MachineProfile
            {
                Name = "Air Assist Diode",
                MaxSValue = 1000,
                HomeBeforeStart = false,
                JobStartGCode = "G21\nM8",
                JobEndGCode = "M9\nM2"
            };
            var store = new JsonStore(tempDir);
            var settings = store.LoadSettings();
            var dialogs = new RecordingDialogService { PreBurnResult = false };

            using var vm = MainViewModelTestHarness.CreateMachineControlViewModel(
                () => doc,
                () => machine,
                settings,
                store,
                dialogs);

            await vm.ToggleConnectCommand.ExecuteAsync(null);
            await vm.StartJobCommand.ExecuteAsync(null);

            var summary = Assert.Single(dialogs.PreBurnCalls);
            Assert.Equal("G21\nM8", summary.CustomJobStartGCode);
            Assert.Equal("M9\nM2", summary.CustomJobEndGCode);
            Assert.Contains(summary.Warnings, w => w.Contains("Custom Job Start/End G-code", StringComparison.OrdinalIgnoreCase));

            var dialogVm = new PreBurnConfirmationViewModel(summary);
            Assert.True(dialogVm.HasCustomGCode);
            Assert.True(dialogVm.HasCustomJobStartGCode);
            Assert.True(dialogVm.HasCustomJobEndGCode);
            Assert.Equal("G21\nM8", dialogVm.CustomJobStartGCodeText);
            Assert.Equal("M9\nM2", dialogVm.CustomJobEndGCodeText);
            Assert.True(dialogVm.HasWarnings);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Theory]
    [InlineData("PreBurnConfirmationDialog.xaml", "CancelButton", "StartBurnButton")]
    [InlineData("UnsavedChangesDialog.xaml", "CancelButton", "SaveButton")]
    [InlineData("WarningConfirmationDialog.xaml", "NoButton", "YesButton")]
    [InlineData("CustomGCodeImportDialog.xaml", "CancelButton", "AcceptButton")]
    public void ConfirmationDialogs_UseDarkTheme_CancelIsEsc_AndConfirmIsNeverDefault(
        string fileName,
        string cancelButtonName,
        string confirmButtonName)
    {
        var doc = XDocument.Load(FindRepoFile("src", "BeamScribe.App", "Views", fileName));
        var root = doc.Root!;

        Assert.Equal("{StaticResource BgWindowBrush}", root.Attribute("Background")?.Value);
        Assert.False(string.IsNullOrWhiteSpace(root.Attribute("AutomationProperties.HelpText")?.Value));

        var cancelButton = root.Descendants(WpfNs + "Button")
            .Single(b => b.Attribute(XamlNs + "Name")?.Value == cancelButtonName);
        Assert.Equal("True", cancelButton.Attribute("IsCancel")?.Value);
        Assert.Equal("{StaticResource CompactButtonStyle}", cancelButton.Attribute("Style")?.Value);

        var confirmButton = root.Descendants(WpfNs + "Button")
            .Single(b => b.Attribute(XamlNs + "Name")?.Value == confirmButtonName);
        Assert.Null(confirmButton.Attribute("IsDefault"));
        Assert.Equal("{StaticResource AccentButtonStyle}", confirmButton.Attribute("Style")?.Value);
    }

    [Fact]
    public void PreBurnConfirmationDialog_HelpText_MatchesTwoButtonFlowWithoutCheckbox()
    {
        var doc = XDocument.Load(FindRepoFile("src", "BeamScribe.App", "Views", "PreBurnConfirmationDialog.xaml"));
        var root = doc.Root!;

        Assert.Empty(root.Descendants(WpfNs + "CheckBox"));

        string? helpText = root.Attribute("AutomationProperties.HelpText")?.Value;
        Assert.False(string.IsNullOrWhiteSpace(helpText));
        Assert.DoesNotContain("checkbox", helpText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("check", helpText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Cancel", helpText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Start Laser Job", helpText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MainWindow_LayerControls_DoNotWireCodeBehindLayerMutationHandlers()
    {
        var doc = XDocument.Load(FindRepoFile("src", "BeamScribe.App", "MainWindow.xaml"));
        var removedHandlers = new HashSet<string>(StringComparer.Ordinal)
        {
            "OnLayerControlGotFocus",
            "OnLayerPropertyEdited",
            "OnLayerTextLostFocus",
            "OnLayerVisibilityOrOutputChanged"
        };

        var offendingAttributes = doc.Descendants()
            .SelectMany(e => e.Attributes())
            .Where(a => removedHandlers.Contains(a.Value))
            .ToList();

        Assert.Empty(offendingAttributes);
    }

    [Fact]
    public void MainViewModel_LayerSyncSelectionAndNoOpAssignment_KeepDocumentCleanAndPushZeroCheckpoints()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            var dialogs = new RecordingDialogService();
            using var vm = MainViewModelTestHarness.CreateMainViewModel(dialogs, store, new StubUpdateService());

            for (int i = 1; i < 30; i++)
            {
                vm.Document.Layers.Add(new LaserLayer
                {
                    Name = $"Layer {i:00}",
                    Order = i
                });
            }

            int historyChanges = 0;
            vm.UndoRedo.HistoryChanged += () => historyChanges++;

            vm.Layers.SyncFromDocument();
            Assert.Equal(30, vm.Layers.Layers.Count);
            Assert.False(vm.IsDirty);
            Assert.Equal(0, historyChanges);

            // Switching selected layer must not mark dirty or push undo checkpoints
            vm.Layers.SelectedLayer = vm.Layers.Layers[5];
            vm.Layers.SelectedLayer = vm.Layers.Layers[12];
            vm.Layers.SelectedLayer = vm.Layers.Layers[0];
            Assert.False(vm.IsDirty);
            Assert.Equal(0, historyChanges);

            // Reassigning properties to their existing values must be a no-op
            var selected = vm.Layers.SelectedLayer!;
            selected.SpeedMmPerMin = selected.SpeedMmPerMin;
            selected.ColorHex = selected.ColorHex;
            selected.Mode = selected.Mode;
            selected.Name = selected.Name;
            selected.IsVisible = selected.IsVisible;
            selected.IsOutputEnabled = selected.IsOutputEnabled;
            Assert.False(vm.IsDirty);
            Assert.Equal(0, historyChanges);

            // Real Name edit marks dirty and pushes 1 coalesced checkpoint
            string originalName = selected.Name;
            selected.Name = "Renamed A";
            selected.Name = "Renamed AB";
            Assert.True(vm.IsDirty);
            Assert.Equal(1, historyChanges);

            Assert.True(vm.UndoRedo.Undo(vm.Document));
            vm.Layers.SyncFromDocument();
            Assert.Equal(originalName, vm.Document.Layers[0].Name);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static string FindRepoFile(params string[] relativeSegments)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "BeamScribe.slnx")))
            {
                string path = Path.Combine([dir.FullName, .. relativeSegments]);
                if (File.Exists(path))
                {
                    return path;
                }
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate repository file: {Path.Combine(relativeSegments)}");
    }
}
