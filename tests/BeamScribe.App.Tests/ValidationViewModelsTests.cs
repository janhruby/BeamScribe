using System;
using System.Collections.Generic;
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

        var vm = new TransformBarViewModel(() => doc, selection, undoRedo, () => mutatedCount++);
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

            Assert.True(vm.TryApplyToSelectedLayer());
            Assert.False(editor.HasValidationErrors);
            Assert.Equal(1, updatedCalls);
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
}
