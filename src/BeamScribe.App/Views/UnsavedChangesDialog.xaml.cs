using System.Windows;
using BeamScribe.App.Services;

namespace BeamScribe.App.Views;

public partial class UnsavedChangesDialog : Window
{
    public UnsavedChangesChoice Choice { get; private set; } = UnsavedChangesChoice.Cancel;

    public UnsavedChangesDialog(string documentName, string actionDescription)
    {
        InitializeComponent();
        HeadingText.Text = $"Save changes to \"{documentName}\"?";
        MessageText.Text = $"Your project has unsaved edits. Save your changes before {actionDescription}, discard them, or cancel to keep working.";
        Loaded += OnDialogLoaded;
    }

    private void OnDialogLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnDialogLoaded;
        CancelButton.Focus();
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        Choice = UnsavedChangesChoice.Save;
        DialogResult = true;
    }

    private void OnDontSaveClick(object sender, RoutedEventArgs e)
    {
        Choice = UnsavedChangesChoice.DontSave;
        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        Choice = UnsavedChangesChoice.Cancel;
        DialogResult = false;
    }
}
