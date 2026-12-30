using System.Windows;
using System.Windows.Input;
using BeamScribe.App.ViewModels;
using BeamScribe.App.Views;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;
using Microsoft.Win32;

namespace BeamScribe.App.Services;

public sealed class WpfDialogService : IDialogService
{
    private static Window? Owner => Application.Current?.MainWindow;

    private static Window? GetActiveOwnerWindow() =>
        Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(w => w.IsActive)
        ?? Owner;

    private static bool? ShowOwnedDialog(Window dialog)
    {
        var owner = GetActiveOwnerWindow();
        var previousFocus = Keyboard.FocusedElement;
        if (owner != null && !ReferenceEquals(owner, dialog))
        {
            dialog.Owner = owner;
        }

        try
        {
            return dialog.ShowDialog();
        }
        finally
        {
            if (previousFocus is UIElement { IsVisible: true, IsEnabled: true, Focusable: true } element)
            {
                Keyboard.Focus(element);
            }
        }
    }

    public void ShowInfo(string message, string title) =>
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public void ShowError(string message, string title) =>
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);

    public bool ConfirmInfo(string message, string title) =>
        MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.No) == MessageBoxResult.Yes;

    public bool ConfirmWarning(string message, string title)
    {
        var dlg = new WarningConfirmationDialog(message, title);
        return ShowOwnedDialog(dlg) == true;
    }

    public UnsavedChangesChoice ConfirmUnsavedChanges(string documentName, string actionDescription)
    {
        var dlg = new UnsavedChangesDialog(documentName, actionDescription);
        return ShowOwnedDialog(dlg) == true ? dlg.Choice : UnsavedChangesChoice.Cancel;
    }

    public CustomGCodeImportChoice ConfirmImportedCustomGCode(IReadOnlyList<ImportedProfileCustomGCode> profilesWithCustomGCode)
    {
        var dlg = new CustomGCodeImportDialog(profilesWithCustomGCode);
        return ShowOwnedDialog(dlg) == true ? dlg.Choice : CustomGCodeImportChoice.Cancel;
    }

    public bool ShowPreBurnConfirmation(PreBurnSummary summary)
    {
        var vm = new PreBurnConfirmationViewModel(summary);
        var dlg = new PreBurnConfirmationDialog(vm);
        return ShowOwnedDialog(dlg) == true;
    }

    public string? OpenFile(string filter)
    {
        var dlg = new OpenFileDialog { Filter = filter };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    public string? SaveFile(string filter, string defaultExt, string fileName)
    {
        var dlg = new SaveFileDialog
        {
            Filter = filter,
            DefaultExt = defaultExt,
            FileName = fileName
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    public TextDialogResult? ShowTextDialog()
    {
        var dlg = new TextDialog { Owner = Owner };
        if (dlg.ShowDialog() != true) return null;
        return new TextDialogResult(dlg.ResultText, dlg.ResultFontFamily, dlg.ResultFontSizeMm, dlg.ResultIsBold, dlg.ResultIsItalic);
    }

    public GridArrayDialogResult? ShowGridArrayDialog()
    {
        var dlg = new GridArrayDialog { Owner = Owner };
        if (dlg.ShowDialog() != true) return null;
        return new GridArrayDialogResult(dlg.Rows, dlg.Columns, dlg.XGapMm, dlg.YGapMm);
    }

    public OffsetDialogResult? ShowOffsetDialog()
    {
        var dlg = new OffsetDialog { Owner = Owner };
        if (dlg.ShowDialog() != true) return null;
        return new OffsetDialogResult(dlg.OffsetMm, dlg.CornerStyle);
    }

    public void ShowPresetsDialog(JsonStore store, LaserLayer? targetLayer, Action onApplied, Action? onBeforeApply = null)
    {
        var vm = new PresetsViewModel(store, targetLayer, onApplied, this, onBeforeApply);
        var dlg = new PresetsDialog(vm) { Owner = Owner };
        dlg.ShowDialog();
    }

    public MachineProfile? ShowMachineSettingsDialog(JsonStore store, Guid? activeProfileId)
    {
        var vm = new MachineSettingsViewModel(store, activeProfileId, this);
        var dlg = new MachineSettingsDialog(vm) { Owner = Owner };
        return dlg.ShowDialog() == true ? vm.SelectedProfile : null;
    }

    public void ShowGCodePreview(ToolpathJob job, MachineProfile machine, IEnumerable<LaserLayer> layers, IReadOnlyList<string> gcode)
    {
        var vm = new GCodePreviewViewModel(job, machine, layers, gcode, this);
        var win = new GCodePreviewWindow(vm) { Owner = Owner };
        win.ShowDialog();
    }

    public bool ShowImportValidationDialog(string fileName, ImportResult result)
    {
        var vm = new ImportValidationViewModel(fileName, result);
        var dlg = new ImportValidationDialog(vm) { Owner = Owner };
        return dlg.ShowDialog() == true;
    }

    public void ShowAboutDialog(AboutDialogInfo info, Action? onCheckForUpdates = null)
    {
        var dlg = new AboutDialog(info, onCheckForUpdates != null) { Owner = Owner };
        dlg.ShowDialog();
        if (dlg.CheckForUpdatesRequested)
        {
            onCheckForUpdates?.Invoke();
        }
    }
}
