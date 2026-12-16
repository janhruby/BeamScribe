using System.Windows;
using BeamScribe.App.ViewModels;

namespace BeamScribe.App.Views;

public partial class PresetsDialog : Window
{
    public PresetsDialog(PresetsViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
    }

    private void OnApplyAndClose(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void OnSaveClose(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
