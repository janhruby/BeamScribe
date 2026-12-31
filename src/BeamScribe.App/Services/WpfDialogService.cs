using System.Windows;
using System.Windows.Input;
using BeamScribe.App.ViewModels;
using BeamScribe.App.Views;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;

namespace BeamScribe.App.Services;

public sealed class WpfDialogService : IDialogService
{
    private readonly IServiceProvider _services;

    public WpfDialogService(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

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
        var vm = new CustomGCodeImportViewModel(profilesWithCustomGCode);
        var dlg = new CustomGCodeImportDialog(vm);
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
        var dlg = new TextDialog();
        return ShowOwnedDialog(dlg) == true
            ? new TextDialogResult(dlg.ResultText, dlg.ResultFontFamily, dlg.ResultFontSizeMm, dlg.ResultIsBold, dlg.ResultIsItalic)
            : null;
    }

    public GridArrayDialogResult? ShowGridArrayDialog()
    {
        var dlg = new GridArrayDialog();
        return ShowOwnedDialog(dlg) == true
            ? new GridArrayDialogResult(dlg.Rows, dlg.Columns, dlg.XGapMm, dlg.YGapMm)
            : null;
    }

    public OffsetDialogResult? ShowOffsetDialog()
    {
        var dlg = new OffsetDialog();
        return ShowOwnedDialog(dlg) == true
            ? new OffsetDialogResult(dlg.OffsetMm, dlg.CornerStyle)
            : null;
    }

    public void ShowPresetsDialog(LaserLayer? targetLayer, Action onApplied, Action? onBeforeApply = null)
    {
        var store = _services.GetRequiredService<IJsonStore>();
        var vm = new PresetsViewModel(store, targetLayer, onApplied, this, this, onBeforeApply);
        var dlg = new PresetsDialog(vm);
        ShowOwnedDialog(dlg);
    }

    public MachineProfile? ShowMachineSettingsDialog(Guid? activeProfileId)
    {
        var store = _services.GetRequiredService<IJsonStore>();
        var vm = new MachineSettingsViewModel(store, activeProfileId, this, this);
        var dlg = new MachineSettingsDialog(vm);
        return ShowOwnedDialog(dlg) == true ? vm.SelectedProfile : null;
    }

    public void ShowGCodePreview(ToolpathJob job, MachineProfile machine, IEnumerable<LaserLayer> layers, IReadOnlyList<string> gcode)
    {
        var fileSystem = _services.GetRequiredService<IFileSystem>();
        var vm = new GCodePreviewViewModel(job, machine, layers, gcode, this, fileSystem);
        var win = new GCodePreviewWindow(vm);
        ShowOwnedDialog(win);
    }

    public bool ShowImportValidationDialog(string fileName, ImportResult result)
    {
        var vm = new ImportValidationViewModel(fileName, result);
        var dlg = new ImportValidationDialog(vm);
        return ShowOwnedDialog(dlg) == true;
    }

    public void ShowAboutDialog(AboutDialogInfo info, Action? onCheckForUpdates = null)
    {
        var clipboard = _services.GetRequiredService<IClipboardService>();
        var launcher = _services.GetRequiredService<IExternalProcessLauncher>();
        var vm = new AboutDialogViewModel(info, onCheckForUpdates != null, clipboard, launcher, this);
        var dlg = new AboutDialog(vm);
        ShowOwnedDialog(dlg);
        if (dlg.CheckForUpdatesRequested)
        {
            onCheckForUpdates?.Invoke();
        }
    }
}
