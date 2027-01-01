using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using BeamScribe.App.Services;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeamScribe.App.ViewModels;

public partial class MachineSettingsViewModel : ObservableObject
{
    private readonly IJsonStore _store;
    private readonly IUserPromptService _prompts;
    private readonly IFileDialogService _fileDialogs;
    private readonly Dictionary<Guid, MachineProfileEditorViewModel> _editors = new();

    public ObservableCollection<MachineProfile> Profiles { get; } = new();

    [ObservableProperty] public partial MachineProfile? SelectedProfile { get; set; }
    [ObservableProperty] public partial MachineProfileEditorViewModel? SelectedProfileEditor { get; set; }

    public Array LaserModes => Enum.GetValues<LaserCommandMode>();
    public Array OriginModes => Enum.GetValues<OriginMode>();
    public Array StreamingModes => Enum.GetValues<GrblStreamingMode>();
    public int[] BaudRates { get; } = { 9600, 38400, 57600, 115200, 230400, 250000 };

    public MachineSettingsViewModel(IJsonStore store, Guid? activeProfileId, IDialogService dialogs)
        : this(store, activeProfileId, dialogs, dialogs)
    {
    }

    public MachineSettingsViewModel(IJsonStore store, Guid? activeProfileId, IUserPromptService prompts, IFileDialogService fileDialogs)
    {
        _store = store;
        _prompts = prompts;
        _fileDialogs = fileDialogs;
        foreach (var p in _store.LoadMachineProfiles())
        {
            Profiles.Add(p);
        }
        SelectedProfile = Profiles.FirstOrDefault(p => p.Id == activeProfileId)
                          ?? Profiles.FirstOrDefault();
    }

    partial void OnSelectedProfileChanged(MachineProfile? value)
    {
        SelectedProfileEditor = value is null ? null : GetOrCreateEditor(value);
    }

    [RelayCommand]
    private void NewProfile()
    {
        var p = new MachineProfile { Name = "New GRBL Laser" };
        Profiles.Add(p);
        SelectedProfile = p;
    }

    [RelayCommand]
    private void DeleteProfile()
    {
        if (SelectedProfile == null || Profiles.Count <= 1) return;
        string profileName = string.IsNullOrWhiteSpace(SelectedProfile.Name) ? "this machine profile" : SelectedProfile.Name;
        if (!_prompts.ConfirmWarning(
                $"Delete machine profile \"{profileName}\"?\n\nThis action cannot be undone.",
                "Delete Machine Profile"))
        {
            return;
        }

        _editors.Remove(SelectedProfile.Id);
        Profiles.Remove(SelectedProfile);
        SelectedProfile = Profiles.FirstOrDefault();
    }

    [RelayCommand]
    private void ImportJson()
    {
        string? path = _fileDialogs.OpenFile("JSON Files (*.json)|*.json");
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            var list = JsonStore.ImportMachineProfiles(path, out int strippedWebhookProfileCount);
            var nonDefaultProfiles = list
                .Where(p => p is not null && MachineProfileLimits.HasNonDefaultCustomGCode(p))
                .Select(p => new ImportedProfileCustomGCode(p.Name, p.JobStartGCode, p.JobEndGCode))
                .ToList();

            if (nonDefaultProfiles.Count > 0)
            {
                var choice = _prompts.ConfirmImportedCustomGCode(nonDefaultProfiles);
                if (choice == CustomGCodeImportChoice.Cancel)
                {
                    return;
                }

                if (choice == CustomGCodeImportChoice.ResetToDefaults)
                {
                    foreach (var p in list)
                    {
                        if (p is null) continue;
                        p.JobStartGCode = MachineProfileLimits.DefaultJobStartGCode;
                        p.JobEndGCode = MachineProfileLimits.DefaultJobEndGCode;
                    }
                }
            }

            foreach (var p in list)
            {
                if (p is null) continue;
                p.Id = Guid.NewGuid();
                Profiles.Add(p);
            }

            if (strippedWebhookProfileCount > 0)
            {
                string profileSummary = strippedWebhookProfileCount == 1
                    ? "1 imported profile"
                    : $"{strippedWebhookProfileCount} imported profiles";
                _prompts.ShowInfo(
                    $"Job webhook settings were disabled and cleared on {profileSummary} for security.\n\nIf you want to use job webhooks, configure them manually in Machine Settings.",
                    "Webhooks Disabled on Import");
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _prompts.ShowError($"Failed to import machine profiles: {ex.Message}", "Import Error");
        }
    }

    [RelayCommand]
    private void ExportJson()
    {
        string? path = _fileDialogs.SaveFile("JSON Files (*.json)|*.json", ".json", "machine_profiles.json");
        if (string.IsNullOrEmpty(path)) return;
        CommitValidEditors();
        JsonStore.ExportMachineProfiles(path, Profiles);
    }

    public bool TrySaveAll()
    {
        if (SelectedProfileEditor is not null && !SelectedProfileEditor.ValidateAll())
        {
            return false;
        }

        foreach (var profile in Profiles)
        {
            if (_editors.TryGetValue(profile.Id, out var editor) && !editor.ValidateAll())
            {
                SelectedProfile = profile;
                return false;
            }
        }

        foreach (var profile in Profiles)
        {
            if (_editors.TryGetValue(profile.Id, out var editor))
            {
                editor.ApplyToModel();
            }
        }

        _store.SaveMachineProfiles(Profiles);
        return true;
    }

    private MachineProfileEditorViewModel GetOrCreateEditor(MachineProfile profile)
    {
        if (!_editors.TryGetValue(profile.Id, out var editor))
        {
            editor = new MachineProfileEditorViewModel(profile);
            _editors[profile.Id] = editor;
        }
        return editor;
    }

    private void CommitValidEditors()
    {
        foreach (var profile in Profiles)
        {
            if (_editors.TryGetValue(profile.Id, out var editor) && !editor.HasErrors)
            {
                editor.ApplyToModel();
            }
        }
    }
}
