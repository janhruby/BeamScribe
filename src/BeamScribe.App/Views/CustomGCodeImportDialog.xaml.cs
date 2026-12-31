using System.Windows;
using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;

namespace BeamScribe.App.Views;

public partial class CustomGCodeImportDialog : Window
{
    private readonly CustomGCodeImportViewModel _vm;

    public CustomGCodeImportChoice Choice => _vm.Choice;

    public CustomGCodeImportDialog(CustomGCodeImportViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(vm);
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        _vm.CloseRequested += OnCloseRequested;
        Loaded += OnDialogLoaded;
        Closed += (_, _) => _vm.CloseRequested -= OnCloseRequested;
    }

    private void OnDialogLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnDialogLoaded;
        CancelButton.Focus();
    }

    private void OnCloseRequested(bool dialogResult) => DialogResult = dialogResult;
}
