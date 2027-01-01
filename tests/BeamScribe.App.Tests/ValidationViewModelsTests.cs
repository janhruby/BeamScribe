using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;

namespace BeamScribe.App.Tests;

public class ValidationViewModelsTests
{
    private sealed class StubDialogService : IDialogService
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
        public void ShowPresetsDialog(LaserLayer? targetLayer, Action onApplied, Action? onBeforeApply = null) { }
        public MachineProfile? ShowMachineSettingsDialog(Guid? activeProfileId) => null;
        public void ShowGCodePreview(ToolpathJob job, MachineProfile machine, IEnumerable<LaserLayer> layers, IReadOnlyList<string> gcode) { }
        public bool ShowImportValidationDialog(string fileName, ImportResult result) => true;
        public void ShowAboutDialog(AboutDialogInfo info, Action? onCheckForUpdates = null) { }
    }

    private static string CreateTempDirectory()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"BeamScribe_ValidationTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static (LaserDocument Doc, RectangleShape Rect, TransformBarViewModel Vm, Func<int> GetMutatedCount) CreateTransformBarWithRectangle()
    {
        var doc = LaserDocument.CreateDefault();
        var rect = new RectangleShape
        {
            Name = "Rect 1",
            LayerId = doc.Layers[0].Id,
            LocalWidth = 40,
            LocalHeight = 20,
            CornerRadius = 2
        };
        doc.Shapes.Add(rect);

        var selection = new SelectionState();
        selection.SelectSingle(rect.Id);
        var undoRedo = new UndoRedoManager();
        int mutatedCount = 0;

        var vm = new TransformBarViewModel(() => doc, selection, undoRedo, new DocumentEditorService(), () => mutatedCount++);
        vm.SyncFromSelection();
        return (doc, rect, vm, () => mutatedCount);
    }

    [Fact]
    public void TransformBar_InvalidWidth_RetainsTextSetsErrorAndDoesNotMutate()
    {
        var (_, rect, vm, getMutated) = CreateTransformBarWithRectangle();
        string? announced = null;
        vm.ValidationAnnouncementRequested += (_, msg) => announced = msg;

        vm.NumW = "0";
        vm.ApplyPositionOrSize(widthEdited: true, heightEdited: false);

        Assert.Equal("0", vm.NumW);
        Assert.True(vm.HasValidationErrors);
        Assert.NotEmpty(vm.GetErrors(nameof(TransformBarViewModel.NumW)));
        Assert.Contains("W", vm.ValidationSummary, StringComparison.Ordinal);
        Assert.Equal(vm.ValidationSummary, announced);
        Assert.Equal(40, rect.LocalWidth);
        Assert.Equal(0, getMutated());
    }

    [Fact]
    public void TransformBar_InvalidFields_MarkEachSpecificFieldAndPreserveTypedText()
    {
        var (_, _, vm, getMutated) = CreateTransformBarWithRectangle();

        vm.NumX = "abc";
        vm.NumY = "NaN";
        vm.NumW = "-5";
        vm.NumH = "0";
        vm.ApplyPositionOrSize(widthEdited: false, heightEdited: false);

        Assert.Equal("abc", vm.NumX);
        Assert.Equal("NaN", vm.NumY);
        Assert.Equal("-5", vm.NumW);
        Assert.Equal("0", vm.NumH);
        Assert.NotEmpty(vm.GetErrors(nameof(TransformBarViewModel.NumX)));
        Assert.NotEmpty(vm.GetErrors(nameof(TransformBarViewModel.NumY)));
        Assert.NotEmpty(vm.GetErrors(nameof(TransformBarViewModel.NumW)));
        Assert.NotEmpty(vm.GetErrors(nameof(TransformBarViewModel.NumH)));

        vm.NumRot = "bad";
        vm.ApplyRotation();
        Assert.Equal("bad", vm.NumRot);
        Assert.NotEmpty(vm.GetErrors(nameof(TransformBarViewModel.NumRot)));

        vm.NumCornerRadius = "-1";
        vm.ApplyCornerRadius();
        Assert.Equal("-1", vm.NumCornerRadius);
        Assert.NotEmpty(vm.GetErrors(nameof(TransformBarViewModel.NumCornerRadius)));

        Assert.Equal(0, getMutated());
    }

    [Fact]
    public void TransformBar_PartialTypingDoesNotPrematurelyError_AndValidEditClearsError()
    {
        var (_, _, vm, getMutated) = CreateTransformBarWithRectangle();

        vm.NumX = "-";
        Assert.False(vm.HasValidationErrors);

        vm.NumX = "10";
        vm.NumW = "abc";
        vm.ApplyPositionOrSize(widthEdited: true, heightEdited: false);
        Assert.True(vm.HasValidationErrors);

        vm.NumW = "50";
        Assert.False(vm.HasValidationErrors);
        Assert.Empty(vm.GetErrors(nameof(TransformBarViewModel.NumW)));
        Assert.Equal(string.Empty, vm.ValidationSummary);

        vm.ApplyPositionOrSize(widthEdited: true, heightEdited: false);
        Assert.Equal(1, getMutated());
    }

    [Fact]
    public void TransformBar_CancelEdit_RestoresValidValueAndClearsError()
    {
        var (_, _, vm, _) = CreateTransformBarWithRectangle();

        vm.NumW = "invalid";
        vm.ApplyPositionOrSize(widthEdited: true, heightEdited: false);
        Assert.True(vm.HasValidationErrors);
        Assert.Equal("invalid", vm.NumW);

        vm.CancelEdit(nameof(TransformBarViewModel.NumW));

        Assert.False(vm.HasValidationErrors);
        Assert.Empty(vm.GetErrors(nameof(TransformBarViewModel.NumW)));
        Assert.Equal("40.00", vm.NumW);
        Assert.Equal(string.Empty, vm.ValidationSummary);
    }

    [Fact]
    public void GridArrayDialogViewModel_ValidatesRangesAndFocusOrder()
    {
        var vm = new GridArrayDialogViewModel
        {
            ColumnsText = "0",
            RowsText = "101",
            XGapText = "abc",
            YGapText = "Infinity"
        };

        Assert.False(vm.TrySubmit());
        Assert.True(vm.HasValidationErrors);
        Assert.Equal(nameof(GridArrayDialogViewModel.ColumnsText), vm.FirstInvalidPropertyName);
        Assert.NotEmpty(vm.ColumnsError);
        Assert.NotEmpty(vm.RowsError);
        Assert.NotEmpty(vm.XGapError);
        Assert.NotEmpty(vm.YGapError);
        Assert.Contains("Columns", vm.ValidationSummary, StringComparison.Ordinal);

        vm.ColumnsText = "4";
        Assert.Equal(string.Empty, vm.ColumnsError);
        Assert.Equal(nameof(GridArrayDialogViewModel.RowsText), vm.FirstInvalidPropertyName);

        vm.RowsText = "3";
        vm.XGapText = "-2.5";
        vm.YGapText = "1,25";

        Assert.True(vm.TrySubmit());
        Assert.False(vm.HasValidationErrors);
        Assert.Equal(4, vm.Columns);
        Assert.Equal(3, vm.Rows);
        Assert.Equal(-2.5, vm.XGapMm, 3);
        Assert.Equal(1.25, vm.YGapMm, 3);
    }

    [Fact]
    public void TextDialogViewModel_ValidatesRequiredTextAndMinimumHeight()
    {
        var vm = new TextDialogViewModel
        {
            Text = "   ",
            FontSizeText = "0.5"
        };

        Assert.False(vm.TrySubmit());
        Assert.True(vm.HasValidationErrors);
        Assert.Equal(nameof(TextDialogViewModel.Text), vm.FirstInvalidPropertyName);
        Assert.NotEmpty(vm.TextError);
        Assert.NotEmpty(vm.FontSizeError);

        vm.Text = "  Laser Cut  ";
        Assert.Equal(string.Empty, vm.TextError);
        Assert.Equal(nameof(TextDialogViewModel.FontSizeText), vm.FirstInvalidPropertyName);

        vm.FontSizeText = "12.5";
        Assert.True(vm.TrySubmit());
        Assert.False(vm.HasValidationErrors);
        Assert.Equal("Laser Cut", vm.ResultText);
        Assert.Equal(12.5, vm.ResultFontSizeMm, 3);
    }

    [Fact]
    public void TextDialogViewModel_RejectsOversizedFontSizeAndTextLength()
    {
        var vm = new TextDialogViewModel
        {
            Text = new string('X', ToolpathLimits.DefaultMaxTextLength + 1),
            FontSizeText = (ToolpathLimits.DefaultMaxFontSizeMm + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
        };

        Assert.False(vm.TrySubmit());
        Assert.True(vm.HasValidationErrors);
        Assert.NotEmpty(vm.TextError);
        Assert.NotEmpty(vm.FontSizeError);

        vm.FontSizeText = "Infinity";
        vm.ValidateField(nameof(TextDialogViewModel.FontSizeText));
        Assert.NotEmpty(vm.FontSizeError);

        vm.Text = "Valid";
        vm.FontSizeText = ToolpathLimits.DefaultMaxFontSizeMm.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(vm.TrySubmit());
        Assert.False(vm.HasValidationErrors);
        Assert.Equal("Valid", vm.ResultText);
        Assert.Equal(ToolpathLimits.DefaultMaxFontSizeMm, vm.ResultFontSizeMm, 3);
    }

    [Fact]
    public void MachineSettingsViewModel_InvalidEditorValuesBlockSaveAndIdentifyFirstInvalidField()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            var vm = new MachineSettingsViewModel(store, null, new StubDialogService());
            var editor = Assert.IsType<MachineProfileEditorViewModel>(vm.SelectedProfileEditor);
            string originalName = vm.SelectedProfile!.Name;

            editor.Name = "   ";
            editor.RxBufferSizeBytesText = "200";
            editor.StatusPollIntervalMsText = "50";
            editor.CommandAckTimeoutSecondsText = "2";

            Assert.False(vm.TrySaveAll());
            Assert.True(editor.HasValidationErrors);
            Assert.Equal(nameof(MachineProfileEditorViewModel.Name), editor.FirstInvalidPropertyName);
            Assert.NotEmpty(editor.NameError);
            Assert.NotEmpty(editor.RxBufferSizeError);
            Assert.NotEmpty(editor.StatusPollIntervalError);
            Assert.NotEmpty(editor.CommandAckTimeoutError);
            Assert.Equal(originalName, vm.SelectedProfile.Name);

            editor.Name = "Workshop Laser";
            editor.WorkAreaWidthText = "600";
            editor.RxBufferSizeBytesText = "64";
            editor.StatusPollIntervalMsText = "0";
            editor.CommandAckTimeoutSecondsText = "0";

            Assert.True(vm.TrySaveAll());
            Assert.False(editor.HasValidationErrors);
            Assert.Equal("Workshop Laser", vm.SelectedProfile.Name);
            Assert.Equal(600, vm.SelectedProfile.WorkAreaWidthMm);
            Assert.Equal(0, vm.SelectedProfile.StatusPollIntervalMs);
            Assert.Equal(0, vm.SelectedProfile.CommandAckTimeoutSeconds);

            var persisted = store.LoadMachineProfiles();
            Assert.Contains(persisted, p => p.Name == "Workshop Laser" && p.WorkAreaWidthMm == 600);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void MachineSettingsViewModel_CustomJobGCode_DefaultsPersistsClearsAndValidates()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            var vm = new MachineSettingsViewModel(store, null, new StubDialogService());
            var editor = Assert.IsType<MachineProfileEditorViewModel>(vm.SelectedProfileEditor);

            Assert.Equal(MachineProfileLimits.DefaultJobStartGCode, editor.JobStartGCode);
            Assert.Equal(MachineProfileLimits.DefaultJobEndGCode, editor.JobEndGCode);

            editor.JobStartGCode = new string('G', MachineProfileLimits.MaxCustomGCodeLength + 1);
            editor.JobEndGCode = "M9\0M2";

            Assert.False(vm.TrySaveAll());
            Assert.True(editor.HasValidationErrors);
            Assert.Equal(nameof(MachineProfileEditorViewModel.JobStartGCode), editor.FirstInvalidPropertyName);
            Assert.NotEmpty(editor.JobStartGCodeError);
            Assert.NotEmpty(editor.JobEndGCodeError);

            editor.JobStartGCode = "G21\r\nM8";
            editor.JobEndGCode = "";

            Assert.True(vm.TrySaveAll());
            Assert.False(editor.HasValidationErrors);
            Assert.Equal("G21\nM8", vm.SelectedProfile!.JobStartGCode);
            Assert.Equal("", vm.SelectedProfile.JobEndGCode);

            var persisted = Assert.Single(store.LoadMachineProfiles());
            Assert.Equal("G21\nM8", persisted.JobStartGCode);
            Assert.Equal("", persisted.JobEndGCode);

            // Unsafe custom G-code commands must produce clear inline errors and block save
            editor.JobStartGCode = "(comment) $32=0";
            editor.JobEndGCode = "M03 S1000";
            Assert.False(vm.TrySaveAll());
            Assert.Contains("$", editor.JobStartGCodeError, StringComparison.Ordinal);
            Assert.Contains("M3/M4", editor.JobEndGCodeError, StringComparison.Ordinal);

            editor.JobStartGCode = "G20";
            editor.JobEndGCode = "G1 S250";
            Assert.False(vm.TrySaveAll());
            Assert.Contains("G20", editor.JobStartGCodeError, StringComparison.Ordinal);
            Assert.Contains("S", editor.JobEndGCodeError, StringComparison.Ordinal);

            editor.JobStartGCode = "G21\nM8\nG4 P1";
            editor.JobEndGCode = "M9\nM5\nM2";
            Assert.True(vm.TrySaveAll());
            Assert.Equal(string.Empty, editor.JobStartGCodeError);
            Assert.Equal(string.Empty, editor.JobEndGCodeError);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void MachineSettingsViewModel_JobWebhooks_ValidatesAndPersists()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            var vm = new MachineSettingsViewModel(store, null, new StubDialogService());
            var editor = Assert.IsType<MachineProfileEditorViewModel>(vm.SelectedProfileEditor);

            Assert.False(editor.EnableJobWebhooks);
            Assert.Equal(string.Empty, editor.JobWebhookUrl);
            Assert.Equal("5", editor.JobWebhookTimeoutSecondsText);
            Assert.True(editor.AbortJobOnStartWebhookFailure);

            // Required when enabled
            editor.EnableJobWebhooks = true;
            editor.JobWebhookTimeoutSecondsText = "31";
            Assert.False(vm.TrySaveAll());
            Assert.NotEmpty(editor.JobWebhookUrlError);
            Assert.NotEmpty(editor.JobWebhookTimeoutError);

            // Invalid scheme rejected
            editor.JobWebhookUrl = "ftp://homeassistant.local/webhook";
            editor.JobWebhookTimeoutSecondsText = "5";
            Assert.False(vm.TrySaveAll());
            Assert.NotEmpty(editor.JobWebhookUrlError);

            // Valid {event} URL passes and persists
            editor.JobWebhookUrl = "http://homeassistant.local:8123/api/webhook/beam_{event}";
            editor.AbortJobOnStartWebhookFailure = false;
            Assert.True(vm.TrySaveAll());
            Assert.False(editor.HasValidationErrors);

            var persisted = Assert.Single(store.LoadMachineProfiles());
            Assert.True(persisted.EnableJobWebhooks);
            Assert.Equal("http://homeassistant.local:8123/api/webhook/beam_{event}", persisted.JobWebhookUrl);
            Assert.Equal(5, persisted.JobWebhookTimeoutSeconds);
            Assert.False(persisted.AbortJobOnStartWebhookFailure);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void PresetsViewModel_InvalidEditorValuesBlockSaveAndApplyToLayer()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);
            var targetLayer = new LaserLayer
            {
                SpeedMmPerMin = 500,
                PowerPercent = 50,
                Passes = 1
            };
            int updatedCalls = 0;

            var vm = new PresetsViewModel(store, targetLayer, () => updatedCalls++, new StubDialogService());
            var editor = Assert.IsType<CuttingPresetEditorViewModel>(vm.SelectedPresetEditor);

            editor.Name = "";
            editor.PowerPercentText = "120";
            editor.SpeedMmPerMinText = "0";
            editor.PassesText = "101";
            editor.HatchIntervalMmText = "0.01";

            Assert.False(vm.TrySaveAll());
            Assert.False(vm.TryApplyToSelectedLayer());
            Assert.True(editor.HasValidationErrors);
            Assert.Equal(nameof(CuttingPresetEditorViewModel.Name), editor.FirstInvalidPropertyName);
            Assert.NotEmpty(editor.NameError);
            Assert.NotEmpty(editor.PowerError);
            Assert.NotEmpty(editor.SpeedError);
            Assert.NotEmpty(editor.PassesError);
            Assert.NotEmpty(editor.HatchIntervalError);
            Assert.Equal(0, updatedCalls);
            Assert.Equal(500, targetLayer.SpeedMmPerMin);
            Assert.Equal(50, targetLayer.PowerPercent);

            editor.Name = "Birch 3mm Cut";
            editor.PowerPercentText = "85";
            editor.SpeedMmPerMinText = "420";
            editor.PassesText = "2";
            editor.HatchIntervalMmText = "0.15";
            editor.AirAssistMode = AirAssistMode.M8Flood;

            Assert.True(vm.TryApplyToSelectedLayer());
            Assert.False(editor.HasValidationErrors);
            Assert.Equal(1, updatedCalls);
            Assert.Equal(AirAssistMode.M8Flood, targetLayer.AirAssistMode);
            Assert.Equal(420, targetLayer.SpeedMmPerMin);
            Assert.Equal(85, targetLayer.PowerPercent);
            Assert.Equal(2, targetLayer.Passes);
            Assert.Equal(0.15, targetLayer.HatchIntervalMm, 3);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ValidationParsing_FallbackParsersAndRangeValidators_PreserveInvariantFormattingAndAllowZero()
    {
        Assert.Equal(12.5, ValidationParsing.ParseDoubleOrDefault("12,5", 99.0), 3);
        Assert.Equal(99.0, ValidationParsing.ParseDoubleOrDefault("NaN", 99.0), 3);
        Assert.Equal(99.0, ValidationParsing.ParseDoubleOrDefault("  ", 99.0), 3);

        Assert.Equal(42, ValidationParsing.ParseIntOrDefault(" 42 ", 7));
        Assert.Equal(7, ValidationParsing.ParseIntOrDefault("42.5", 7));
        Assert.Equal(7, ValidationParsing.ParseIntOrDefault(null, 7));

        Assert.Null(ValidationParsing.ValidateDoubleRange("0.1", 0.1, 20.0, "Frame Power (%)"));
        var doubleWithUnitError = ValidationParsing.ValidateDoubleRange("0.001", 0.005, 10.0, "Curve Tolerance", "mm");
        Assert.Equal("Curve Tolerance must be a number between 0.005 and 10 mm.", doubleWithUnitError?.ErrorMessage);

        var doubleWithoutUnitError = ValidationParsing.ValidateDoubleRange("25", 0.1, 20.0, "Frame Power (%)");
        Assert.Equal("Frame Power (%) must be a number between 0.1 and 20.", doubleWithoutUnitError?.ErrorMessage);

        Assert.Null(ValidationParsing.ValidateIntRange("32", 32, 127, "RX Buffer Size", "bytes"));
        var intError = ValidationParsing.ValidateIntRange("0", 32, 127, "RX Buffer Size", "bytes");
        Assert.Equal("RX Buffer Size must be an integer between 32 and 127 bytes.", intError?.ErrorMessage);

        Assert.Null(ValidationParsing.ValidateIntRange("0", 100, 5000, "Status Poll Interval", "ms", allowZero: true));
        Assert.Null(ValidationParsing.ValidateIntRange("250", 100, 5000, "Status Poll Interval", "ms", allowZero: true));
        var allowZeroError = ValidationParsing.ValidateIntRange("50", 100, 5000, "Status Poll Interval", "ms", allowZero: true);
        Assert.Equal("Status Poll Interval must be 0 (disabled) or an integer between 100 and 5000 ms.", allowZeroError?.ErrorMessage);
    }

    [Fact]
    public void MachineProfileAndPresetEditors_PreserveExactRangeErrorMessages()
    {
        var machineEditor = new MachineProfileEditorViewModel(new MachineProfile())
        {
            WorkAreaWidthText = "1",
            MaxSValueText = "0",
            FramePowerPercentText = "50",
            FrameSpeedMmPerMinText = "10",
            StatusPollIntervalMsText = "50",
            CommandAckTimeoutSecondsText = "2"
        };

        Assert.False(machineEditor.ValidateAll());
        Assert.Equal("Work Area Width must be a number between 10 and 10000 mm.", machineEditor.WorkAreaWidthError);
        Assert.Equal("Max Spindle S ($30) must be an integer between 1 and 10000.", machineEditor.MaxSValueError);
        Assert.Equal("Frame Power (%) must be a number between 0.1 and 20.", machineEditor.FramePowerError);
        Assert.Equal("Frame Speed must be a number between 100 and 60000 mm/min.", machineEditor.FrameSpeedError);
        Assert.Equal("Status Poll Interval must be 0 (disabled) or an integer between 100 and 5000 ms.", machineEditor.StatusPollIntervalError);
        Assert.Equal("Command ACK Timeout must be 0 (disabled) or an integer between 5 and 600 s.", machineEditor.CommandAckTimeoutError);

        var presetEditor = new CuttingPresetEditorViewModel(new CuttingPreset())
        {
            KerfOffsetMmText = "2000",
            HatchAngleDegText = "400",
            PassesText = "0",
            PowerPercentText = "-1"
        };

        Assert.False(presetEditor.ValidateAll());
        Assert.Equal("Kerf Offset must be a number between -1000 and 1000 mm.", presetEditor.KerfOffsetError);
        Assert.Equal("Hatch Angle must be a number between -360 and 360 degrees.", presetEditor.HatchAngleError);
        Assert.Equal("Passes must be an integer between 1 and 100.", presetEditor.PassesError);
        Assert.Equal("Power (%) must be a number between 0 and 100.", presetEditor.PowerError);
    }

    [Fact]
    public void TransformBar_CollectsMultipleErrorsInFieldOrder_AndDoesNotRevalidateDuringSync()
    {
        var (_, _, vm, _) = CreateTransformBarWithRectangle();
        int validationSummaryChanges = 0;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ValidatedViewModelBase.ValidationSummary))
            {
                validationSummaryChanges++;
            }
        };

        vm.NumX = "bad-x";
        vm.NumW = "0";
        vm.ApplyPositionOrSize(widthEdited: true, heightEdited: false);

        Assert.True(vm.HasValidationErrors);
        Assert.Equal(
            "X must be a valid number (mm). W must be a number of at least 0.1 mm.",
            vm.ValidationSummary);

        int changesBeforeSync = validationSummaryChanges;
        vm.SyncFromSelection();
        Assert.False(vm.HasValidationErrors);
        Assert.Equal(string.Empty, vm.ValidationSummary);
        Assert.True(validationSummaryChanges >= changesBeforeSync);
    }

    [Theory]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
    [InlineData("de-DE")]
    public void ImportValidationViewModel_BuildPlainTextReport_IsDeterministicAcrossLocales(string cultureName)
    {
        var result = new ImportResult
        {
            RootGroup = new GroupShape
            {
                Children = { new LineShape { X1 = 0, Y1 = 0, X2 = 12.5, Y2 = 25.5 } }
            },
            Summary = new ImportSummary
            {
                FileFormat = "SVG",
                DetectedUnits = "mm",
                BoundsWidthMm = 12.5,
                BoundsHeightMm = 25.5,
                ShapeCount = 1,
                ClosedPathCount = 0,
                OpenPathCount = 1,
                TotalVertices = 1200
            }
        };
        result.AddIssue(new ImportIssue(
            ImportIssueSeverity.Warning,
            "SVG_UNSUPPORTED_FILTER",
            "Unsupported filter ignored",
            "Filter elements are skipped during import.",
            "Flatten filters to vector paths before exporting.",
            Count: 3));

        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);

            var vm = new ImportValidationViewModel("panel.svg", result);
            string report = vm.BuildPlainTextReport();

            Assert.Contains("BeamScribe Import Validation Report - panel.svg (SVG)", report, StringComparison.Ordinal);
            Assert.Contains("Import warnings detected", report, StringComparison.Ordinal);
            Assert.Contains("Units: mm  |  Size: 12.5 x 25.5 mm  |  Shapes: 1 (0 closed, 1 open, 1,200 vertices)", report, StringComparison.Ordinal);
            Assert.Contains("[WARNING] Unsupported filter ignored (x3) [SVG_UNSUPPORTED_FILTER]", report, StringComparison.Ordinal);
            Assert.Contains("  Detail: Filter elements are skipped during import.", report, StringComparison.Ordinal);
            Assert.Contains("  How to fix: Flatten filters to vector paths before exporting.", report, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void ValidatedViewModelBase_ValidateField_ValidatesInvalidAndValidFieldsAcrossSubclasses()
    {
        var machineEditor = new MachineProfileEditorViewModel(new MachineProfile())
        {
            WorkAreaWidthText = "1",
            MaxSValueText = "0"
        };
        machineEditor.ValidateField(nameof(MachineProfileEditorViewModel.WorkAreaWidthText));
        Assert.True(machineEditor.HasValidationErrors);
        Assert.Equal(nameof(MachineProfileEditorViewModel.WorkAreaWidthText), machineEditor.FirstInvalidPropertyName);
        Assert.NotEmpty(machineEditor.WorkAreaWidthError);
        Assert.Equal(string.Empty, machineEditor.MaxSValueError);

        machineEditor.WorkAreaWidthText = "400";
        machineEditor.ValidateField(nameof(MachineProfileEditorViewModel.WorkAreaWidthText));
        Assert.False(machineEditor.HasValidationErrors);
        Assert.Equal(string.Empty, machineEditor.WorkAreaWidthError);
        Assert.Equal(string.Empty, machineEditor.ValidationSummary);

        var presetEditor = new CuttingPresetEditorViewModel(new CuttingPreset())
        {
            PowerPercentText = "150",
            PassesText = "0"
        };
        presetEditor.ValidateField(nameof(CuttingPresetEditorViewModel.PowerPercentText));
        Assert.True(presetEditor.HasValidationErrors);
        Assert.Equal(nameof(CuttingPresetEditorViewModel.PowerPercentText), presetEditor.FirstInvalidPropertyName);
        Assert.NotEmpty(presetEditor.PowerError);
        Assert.Equal(string.Empty, presetEditor.PassesError);

        presetEditor.PowerPercentText = "75";
        presetEditor.ValidateField(nameof(CuttingPresetEditorViewModel.PowerPercentText));
        Assert.False(presetEditor.HasValidationErrors);
        Assert.Equal(string.Empty, presetEditor.PowerError);

        var gridVm = new GridArrayDialogViewModel
        {
            ColumnsText = "0",
            RowsText = "101"
        };
        gridVm.ValidateField(nameof(GridArrayDialogViewModel.RowsText));
        Assert.True(gridVm.HasValidationErrors);
        Assert.Equal(nameof(GridArrayDialogViewModel.RowsText), gridVm.FirstInvalidPropertyName);
        Assert.NotEmpty(gridVm.RowsError);
        Assert.Equal(string.Empty, gridVm.ColumnsError);

        gridVm.RowsText = "4";
        gridVm.ValidateField(nameof(GridArrayDialogViewModel.RowsText));
        Assert.False(gridVm.HasValidationErrors);

        var textVm = new TextDialogViewModel { Text = "   " };
        textVm.ValidateField(nameof(TextDialogViewModel.Text));
        Assert.True(textVm.HasValidationErrors);
        Assert.Equal(nameof(TextDialogViewModel.Text), textVm.FirstInvalidPropertyName);
        Assert.NotEmpty(textVm.TextError);

        textVm.Text = "BeamScribe";
        textVm.ValidateField(nameof(TextDialogViewModel.Text));
        Assert.False(textVm.HasValidationErrors);

        var offsetVm = new OffsetDialogViewModel { OffsetText = "0" };
        offsetVm.ValidateField(nameof(OffsetDialogViewModel.OffsetText));
        Assert.True(offsetVm.HasValidationErrors);
        Assert.Equal(nameof(OffsetDialogViewModel.OffsetText), offsetVm.FirstInvalidPropertyName);
        Assert.NotEmpty(offsetVm.OffsetError);

        offsetVm.OffsetText = "3.5";
        offsetVm.ValidateField(nameof(OffsetDialogViewModel.OffsetText));
        Assert.False(offsetVm.HasValidationErrors);

        var (_, _, transformVm, _) = CreateTransformBarWithRectangle();
        transformVm.NumW = "0";
        transformVm.ValidateField(nameof(TransformBarViewModel.NumW));
        Assert.True(transformVm.HasValidationErrors);
        Assert.Equal(nameof(TransformBarViewModel.NumW), transformVm.FirstInvalidPropertyName);

        transformVm.NumW = "40";
        transformVm.ValidateField(nameof(TransformBarViewModel.NumW));
        Assert.False(transformVm.HasValidationErrors);
    }

    [Fact]
    public void ValidatedViewModelBase_ValidateField_IgnoresNullEmptyAndUnlistedPropertyNames()
    {
        var machineEditor = new MachineProfileEditorViewModel(new MachineProfile())
        {
            Name = "   "
        };

        machineEditor.ValidateField(null!);
        machineEditor.ValidateField(string.Empty);
        machineEditor.ValidateField("DoesNotExist");
        machineEditor.ValidateField(nameof(MachineProfileEditorViewModel.BaudRate));
        Assert.False(machineEditor.HasValidationErrors);

        machineEditor.ValidateField(nameof(MachineProfileEditorViewModel.Name));
        Assert.True(machineEditor.HasValidationErrors);

        // Unknown/unlisted names must not throw or clear existing errors
        machineEditor.ValidateField(null!);
        machineEditor.ValidateField(string.Empty);
        machineEditor.ValidateField("DoesNotExist");
        machineEditor.ValidateField(nameof(MachineProfileEditorViewModel.BaudRate));
        Assert.True(machineEditor.HasValidationErrors);
        Assert.NotEmpty(machineEditor.NameError);

        var presetEditor = new CuttingPresetEditorViewModel(new CuttingPreset());
        presetEditor.ValidateField(nameof(CuttingPresetEditorViewModel.Material));
        Assert.False(presetEditor.HasValidationErrors);

        var offsetVm = new OffsetDialogViewModel();
        offsetVm.ValidateField(nameof(OffsetDialogViewModel.SelectedCornerStyle));
        Assert.False(offsetVm.HasValidationErrors);
    }
}
