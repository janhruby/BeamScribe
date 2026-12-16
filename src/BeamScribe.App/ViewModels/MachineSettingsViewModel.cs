using System;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using Microsoft.Win32;

namespace BeamScribe.App.ViewModels;

public partial class MachineSettingsViewModel : ObservableObject
{
    private readonly JsonStore _store;

    public ObservableCollection<MachineProfile> Profiles { get; } = new();

    [ObservableProperty] public partial MachineProfile? SelectedProfile { get; set; }

    public Array LaserModes => Enum.GetValues<LaserCommandMode>();
    public Array OriginModes => Enum.GetValues<OriginMode>();
    public Array StreamingModes => Enum.GetValues<GrblStreamingMode>();
    public int[] BaudRates { get; } = { 9600, 38400, 57600, 115200, 230400, 250000 };

    public MachineSettingsViewModel(JsonStore store, Guid? activeProfileId)
    {
        _store = store;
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
        var dlg = new OpenFileDialog { Filter = "JSON Files (*.json)|*.json" };
        if (dlg.ShowDialog() != true) return;
        var list = JsonStore.ImportMachineProfiles(dlg.FileName);
        foreach (var p in list)
        {
            p.Id = Guid.NewGuid();
            Profiles.Add(p);
        }
    }

    [RelayCommand]
    private void ExportJson()
    {
        var dlg = new SaveFileDialog { Filter = "JSON Files (*.json)|*.json", FileName = "machine_profiles.json" };
        if (dlg.ShowDialog() != true) return;
        JsonStore.ExportMachineProfiles(dlg.FileName, Profiles);
    }

    public void SaveAll()
    {
        _store.SaveMachineProfiles(Profiles);
    }
}
