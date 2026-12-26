using System.Windows;
using System.Windows.Controls;
using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;

namespace BeamScribe.App.Views;

public partial class PresetsDialog : Window
{
    private readonly PresetsViewModel _vm;

    public PresetsDialog(PresetsViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
    }

    private void OnFieldLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string fieldName })
        {
            _vm.SelectedPresetEditor?.ValidateField(fieldName);
        }
    }

    private void OnApplyAndClose(object sender, RoutedEventArgs e)
    {
        if (!_vm.TryApplyToSelectedLayer())
        {
            if (_vm.SelectedPresetEditor?.HasValidationErrors == true)
            {
                LiveRegionHelper.Announce(ErrorSummaryText);
                FocusFirstInvalidControl();
            }
            return;
        }

        DialogResult = true;
    }

    private void OnSaveClose(object sender, RoutedEventArgs e)
    {
        if (!_vm.TrySaveAll())
        {
            LiveRegionHelper.Announce(ErrorSummaryText);
            FocusFirstInvalidControl();
            return;
        }

        DialogResult = true;
    }

    private void FocusFirstInvalidControl()
    {
        TextBox? target = _vm.SelectedPresetEditor?.FirstInvalidPropertyName switch
        {
            nameof(CuttingPresetEditorViewModel.Name) => NameInput,
            nameof(CuttingPresetEditorViewModel.ThicknessMmText) => ThicknessInput,
            nameof(CuttingPresetEditorViewModel.SpeedMmPerMinText) => SpeedInput,
            nameof(CuttingPresetEditorViewModel.PowerPercentText) => PowerInput,
            nameof(CuttingPresetEditorViewModel.PassesText) => PassesInput,
            nameof(CuttingPresetEditorViewModel.HatchIntervalMmText) => HatchIntervalInput,
            nameof(CuttingPresetEditorViewModel.HatchAngleDegText) => HatchAngleInput,
            nameof(CuttingPresetEditorViewModel.OverscanMmText) => OverscanInput,
            nameof(CuttingPresetEditorViewModel.KerfOffsetMmText) => KerfOffsetInput,
            nameof(CuttingPresetEditorViewModel.DashLengthMmText) => DashLengthInput,
            nameof(CuttingPresetEditorViewModel.DashGapMmText) => DashGapInput,
            _ => null
        };

        if (target is not null)
        {
            target.BringIntoView();
            target.Focus();
            target.SelectAll();
        }
    }
}
