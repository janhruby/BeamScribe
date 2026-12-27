using System.Windows;
using BeamScribe.App.ViewModels;

namespace BeamScribe.App.Views;

public partial class PreBurnConfirmationDialog : Window
{
    public PreBurnConfirmationDialog(PreBurnConfirmationViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        Loaded += OnDialogLoaded;
    }

    private void OnDialogLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnDialogLoaded;
        CancelButton.Focus();
    }

    private void OnStartBurnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
