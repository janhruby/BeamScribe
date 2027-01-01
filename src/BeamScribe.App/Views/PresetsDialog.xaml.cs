using System.Windows;
using BeamScribe.App.Controls;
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

    private void OnApplyAndClose(object sender, RoutedEventArgs e)
    {
        if (!_vm.TryApplyToSelectedLayer())
        {
            if (_vm.SelectedPresetEditor?.HasValidationErrors == true)
            {
                ValidationAssist.AnnounceAndFocusFirstInvalid(this, ErrorSummaryBanner, _vm.SelectedPresetEditor);
            }
            return;
        }

        DialogResult = true;
    }

    private void OnSaveClose(object sender, RoutedEventArgs e)
    {
        if (!_vm.TrySaveAll())
        {
            ValidationAssist.AnnounceAndFocusFirstInvalid(this, ErrorSummaryBanner, _vm.SelectedPresetEditor);
            return;
        }

        DialogResult = true;
    }
}
