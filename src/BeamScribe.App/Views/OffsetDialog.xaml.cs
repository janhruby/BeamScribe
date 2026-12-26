using System.Windows;
using BeamScribe.App.Services;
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

    private void OnOffsetLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.ValidateField(nameof(OffsetDialogViewModel.OffsetText));

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.TrySubmit())
        {
            LiveRegionHelper.Announce(ErrorSummaryText);
            OffsetInput.Focus();
            OffsetInput.SelectAll();
            return;
        }

        DialogResult = true;
    }
}
