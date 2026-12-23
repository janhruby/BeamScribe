using System;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BeamScribe.App.Services;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;

namespace BeamScribe.App.ViewModels;

public partial class MachineSettingsViewModel : ObservableObject
{
    private readonly JsonStore _store;
    private readonly IDialogService _dialogs;

    public ObservableCollection<MachineProfile> Profiles { get; } = new();

    [ObservableProperty] public partial MachineProfile? SelectedProfile { get; set; }

    public Array LaserModes => Enum.GetValues<LaserCommandMode>();
    public Array OriginModes => Enum.GetValues<OriginMode>();
    public Array StreamingModes => Enum.GetValues<GrblStreamingMode>();
    public int[] BaudRates { get; } = { 9600, 38400, 57600, 115200, 230400, 250000 };

    public MachineSettingsViewModel(JsonStore store, Guid? activeProfileId, IDialogService dialogs)
    {
        _store = store;
        _dialogs = dialogs;
        foreach (var p in _store.LoadMachineProfiles())
        {
            Profiles.Add(p);
        }
        SelectedProfile = Profiles.FirstOrDefault(p => p.Id == activeProfileId)
                          ?? Profiles.FirstOrDefault();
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
        Profiles.Remove(SelectedProfile);
        SelectedProfile = Profiles.FirstOrDefault();
    }

    [RelayCommand]
    private void ImportJson()
    {
        string? path = _dialogs.OpenFile("JSON Files (*.json)|*.json");
        if (string.IsNullOrEmpty(path)) return;
        var list = JsonStore.ImportMachineProfiles(path);
        foreach (var p in list)
        {
            p.Id = Guid.NewGuid();
            Profiles.Add(p);
        }
    }

    [RelayCommand]
    private void ExportJson()
    {
        string? path = _dialogs.SaveFile("JSON Files (*.json)|*.json", ".json", "machine_profiles.json");
        if (string.IsNullOrEmpty(path)) return;
        JsonStore.ExportMachineProfiles(path, Profiles);
    }

    public void SaveAll()
    {
        _store.SaveMachineProfiles(Profiles);
    }
}
