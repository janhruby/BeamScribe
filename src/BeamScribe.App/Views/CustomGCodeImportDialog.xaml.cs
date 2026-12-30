using System.Windows;
using BeamScribe.App.Services;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Views;

public partial class CustomGCodeImportDialog : Window
{
    private sealed record ProfileItem(
        string ProfileName,
        string JobStartGCode,
        string JobEndGCode,
        bool HasCustomStart,
        bool HasCustomEnd);

    public CustomGCodeImportChoice Choice { get; private set; } = CustomGCodeImportChoice.Cancel;

    public CustomGCodeImportDialog(IReadOnlyList<ImportedProfileCustomGCode> profilesWithCustomGCode)
    {
        ArgumentNullException.ThrowIfNull(profilesWithCustomGCode);
        InitializeComponent();
        ProfilesList.ItemsSource = profilesWithCustomGCode
            .Select(p => new ProfileItem(
                p.ProfileName,
                p.JobStartGCode,
                p.JobEndGCode,
                MachineProfileLimits.IsNonDefaultJobStartGCode(p.JobStartGCode),
                MachineProfileLimits.IsNonDefaultJobEndGCode(p.JobEndGCode)))
            .ToList();
        Loaded += OnDialogLoaded;
    }

    private void OnDialogLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnDialogLoaded;
        CancelButton.Focus();
    }

    private void OnAcceptClick(object sender, RoutedEventArgs e)
    {
        Choice = CustomGCodeImportChoice.AcceptCustomGCode;
        DialogResult = true;
    }

    private void OnResetToDefaultsClick(object sender, RoutedEventArgs e)
    {
        Choice = CustomGCodeImportChoice.ResetToDefaults;
        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        Choice = CustomGCodeImportChoice.Cancel;
        DialogResult = false;
    }
}
