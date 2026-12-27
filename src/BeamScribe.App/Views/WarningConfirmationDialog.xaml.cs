using System.Windows;
using System.Windows.Automation;

namespace BeamScribe.App.Views;

public partial class WarningConfirmationDialog : Window
{
    public WarningConfirmationDialog(string message, string title)
    {
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        AutomationProperties.SetName(this, title);
        Loaded += OnDialogLoaded;
    }

    private void OnDialogLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnDialogLoaded;
        NoButton.Focus();
    }

    private void OnYesClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
