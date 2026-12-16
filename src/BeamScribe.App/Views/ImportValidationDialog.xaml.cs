using System.Windows;
using BeamScribe.App.ViewModels;

namespace BeamScribe.App.Views;

public partial class ImportValidationDialog : Window
{
    private readonly ImportValidationViewModel _vm;

    public ImportValidationDialog(ImportValidationViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
    }

    private void OnCopyReportClick(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(_vm.BuildPlainTextReport());
        CopyReportButton.Content = "Copied!";
    }

    private void OnImportAnywayClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
