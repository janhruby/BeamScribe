using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;

namespace BeamScribe.App.Views;

public partial class TextDialog : Window
{
    public TextDialogViewModel ViewModel { get; }

    public string ResultText => ViewModel.ResultText;
    public string ResultFontFamily => ViewModel.SelectedFontFamily;
    public double ResultFontSizeMm => ViewModel.ResultFontSizeMm;
    public bool ResultIsBold => ViewModel.IsBold;
    public bool ResultIsItalic => ViewModel.IsItalic;

    public TextDialog()
    {
        InitializeComponent();
        ViewModel = new TextDialogViewModel();
        DataContext = ViewModel;

        var fonts = Fonts.SystemFontFamilies
            .Select(f => f.Source)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToList();
        FontCombo.ItemsSource = fonts;
        ViewModel.SelectedFontFamily = fonts.FirstOrDefault(f => f.Equals("Arial", StringComparison.OrdinalIgnoreCase))
                                       ?? fonts.FirstOrDefault()
                                       ?? "Arial";
        Loaded += (_, _) =>
        {
            PromptTextBox.Focus();
            PromptTextBox.SelectAll();
        };
    }

    private void OnTextLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.ValidateField(nameof(TextDialogViewModel.Text));

    private void OnSizeLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.ValidateField(nameof(TextDialogViewModel.FontSizeText));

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
            nameof(TextDialogViewModel.Text) => PromptTextBox,
            nameof(TextDialogViewModel.FontSizeText) => SizeInput,
            _ => null
        };

        if (target is not null)
        {
            target.Focus();
            target.SelectAll();
        }
    }
}
