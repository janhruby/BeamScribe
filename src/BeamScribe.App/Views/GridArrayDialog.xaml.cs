using System.Windows;
using BeamScribe.App.Controls;
using BeamScribe.App.ViewModels;

namespace BeamScribe.App.Views;

public partial class GridArrayDialog : Window
{
    public GridArrayDialogViewModel ViewModel { get; }

    public int Columns => ViewModel.Columns;
    public int Rows => ViewModel.Rows;
    public double XGapMm => ViewModel.XGapMm;
    public double YGapMm => ViewModel.YGapMm;

    public GridArrayDialog()
    {
        InitializeComponent();
        ViewModel = new GridArrayDialogViewModel();
        DataContext = ViewModel;
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.TrySubmit())
        {
            ValidationAssist.AnnounceAndFocusFirstInvalid(this, ErrorSummaryBanner, ViewModel);
            return;
        }

        DialogResult = true;
    }
}
