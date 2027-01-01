using System.Windows;
using BeamScribe.App.Controls;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Geometry;

namespace BeamScribe.App.Views;

public partial class OffsetDialog : Window
{
    public OffsetDialogViewModel ViewModel { get; }

    public double OffsetMm => ViewModel.OffsetMm;
    public OffsetCornerStyle CornerStyle => ViewModel.SelectedCornerStyle;

    public OffsetDialog()
    {
        InitializeComponent();
        ViewModel = new OffsetDialogViewModel();
        DataContext = ViewModel;

        Loaded += (_, _) =>
        {
            OffsetInput.Focus();
            OffsetInput.SelectAll();
        };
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
