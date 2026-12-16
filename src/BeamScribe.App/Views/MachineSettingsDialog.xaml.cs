using System.Windows;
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

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        _vm.SaveAll();
        DialogResult = true;
    }
}
