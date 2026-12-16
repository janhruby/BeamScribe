using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace BeamScribe.App.Views;

public partial class TextDialog : Window
{
    public string ResultText { get; private set; } = "BeamScribe";
    public string ResultFontFamily { get; private set; } = "Arial";
    public double ResultFontSizeMm { get; private set; } = 20;
    public bool ResultIsBold { get; private set; }
    public bool ResultIsItalic { get; private set; }

    public TextDialog()
    {
        InitializeComponent();
        var fonts = Fonts.SystemFontFamilies
            .Select(f => f.Source)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToList();
        FontCombo.ItemsSource = fonts;
        FontCombo.SelectedItem = fonts.FirstOrDefault(f => f.Equals("Arial", StringComparison.OrdinalIgnoreCase))
                                 ?? fonts.FirstOrDefault();
        Loaded += (_, _) =>
        {
            PromptTextBox.Focus();
            PromptTextBox.SelectAll();
        };
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        string text = PromptTextBox.Text.Trim();
        if (string.IsNullOrEmpty(text))
        {
            MessageBox.Show("Please enter text.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (!double.TryParse(SizeInput.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double size) || size <= 0.5)
        {
            MessageBox.Show("Font height must be > 0.5 mm.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        ResultText = text;
        ResultFontFamily = FontCombo.SelectedItem as string ?? "Arial";
        ResultFontSizeMm = size;
        ResultIsBold = BoldCheck.IsChecked == true;
        ResultIsItalic = ItalicCheck.IsChecked == true;
        DialogResult = true;
    }
}
