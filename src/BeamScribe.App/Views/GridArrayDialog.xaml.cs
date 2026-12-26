using System.Windows;
using System.Windows.Controls;
using BeamScribe.App.Services;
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

    private void OnColsLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.ValidateField(nameof(GridArrayDialogViewModel.ColumnsText));

    private void OnRowsLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.ValidateField(nameof(GridArrayDialogViewModel.RowsText));

    private void OnXGapLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.ValidateField(nameof(GridArrayDialogViewModel.XGapText));

    private void OnYGapLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.ValidateField(nameof(GridArrayDialogViewModel.YGapText));

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.TrySubmit())
        {
            LiveRegionHelper.Announce(ErrorSummaryText);
            FocusFirstInvalidControl();
            return;
        }

        DialogResult = true;
    }

    private void FocusFirstInvalidControl()
    {
        TextBox? target = ViewModel.FirstInvalidPropertyName switch
        {
            nameof(GridArrayDialogViewModel.ColumnsText) => ColsInput,
            nameof(GridArrayDialogViewModel.RowsText) => RowsInput,
            nameof(GridArrayDialogViewModel.XGapText) => XGapInput,
            nameof(GridArrayDialogViewModel.YGapText) => YGapInput,
            _ => null
        };

        if (target is not null)
        {
            target.Focus();
            target.SelectAll();
        }
    }
}
