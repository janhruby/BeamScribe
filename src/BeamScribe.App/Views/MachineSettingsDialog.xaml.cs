using System.Windows;
using System.Windows.Controls;
using BeamScribe.App.ViewModels;

namespace BeamScribe.App.Views;

public partial class MachineSettingsDialog : Window
{
    private readonly MachineSettingsViewModel _vm;

    public MachineSettingsDialog(MachineSettingsViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
    }

    private void OnFieldLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string fieldName })
        {
            _vm.SelectedProfileEditor?.ValidateField(fieldName);
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (!_vm.TrySaveAll())
        {
            ErrorSummaryBanner.Announce();
            FocusFirstInvalidControl();
            return;
        }

        DialogResult = true;
    }

    private void FocusFirstInvalidControl()
    {
        TextBox? target = _vm.SelectedProfileEditor?.FirstInvalidPropertyName switch
        {
            nameof(MachineProfileEditorViewModel.Name) => NameInput,
            nameof(MachineProfileEditorViewModel.WorkAreaWidthText) => WorkAreaWidthInput,
            nameof(MachineProfileEditorViewModel.WorkAreaHeightText) => WorkAreaHeightInput,
            nameof(MachineProfileEditorViewModel.MaxSValueText) => MaxSValueInput,
            nameof(MachineProfileEditorViewModel.FramePowerPercentText) => FramePowerInput,
            nameof(MachineProfileEditorViewModel.FrameSpeedMmPerMinText) => FrameSpeedInput,
            nameof(MachineProfileEditorViewModel.FirePowerPercentText) => FirePowerInput,
            nameof(MachineProfileEditorViewModel.CurveToleranceMmText) => CurveToleranceInput,
            nameof(MachineProfileEditorViewModel.RxBufferSizeBytesText) => RxBufferSizeInput,
            nameof(MachineProfileEditorViewModel.StatusPollIntervalMsText) => StatusPollIntervalInput,
            nameof(MachineProfileEditorViewModel.CommandAckTimeoutSecondsText) => CommandAckTimeoutInput,
            nameof(MachineProfileEditorViewModel.JobStartGCode) => JobStartGCodeInput,
            nameof(MachineProfileEditorViewModel.JobEndGCode) => JobEndGCodeInput,
            nameof(MachineProfileEditorViewModel.JobWebhookUrl) => JobWebhookUrlInput,
            nameof(MachineProfileEditorViewModel.JobWebhookTimeoutSecondsText) => JobWebhookTimeoutInput,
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
