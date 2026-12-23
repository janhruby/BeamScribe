using System;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BeamScribe.App.Services;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;

namespace BeamScribe.App.ViewModels;

public partial class PresetsViewModel : ObservableObject
{
    private readonly JsonStore _store;
    private readonly LaserLayer? _targetLayer;
    private readonly IDialogService _dialogs;
    private readonly Action? _onBeforeApply;
    private readonly Action? _onLayerUpdated;

    public ObservableCollection<CuttingPreset> Presets { get; } = new();
    public ObservableCollection<CuttingPreset> FilteredPresets { get; } = new();

    [ObservableProperty] public partial CuttingPreset? SelectedPreset { get; set; }
    [ObservableProperty] public partial string SearchText { get; set; }

    public Array OperationModes => Enum.GetValues<LaserOperationMode>();

    public PresetsViewModel(JsonStore store, LaserLayer? targetLayer, Action? onLayerUpdated, IDialogService dialogs, Action? onBeforeApply = null)
    {
        _store = store;
        _targetLayer = targetLayer;
        _dialogs = dialogs;
        _onBeforeApply = onBeforeApply;
        _onLayerUpdated = onLayerUpdated;
        SearchText = string.Empty;

        foreach (var p in _store.LoadCuttingPresets())
        {
            Presets.Add(p);
        }
        RefreshFilter();
        SelectedPreset = FilteredPresets.FirstOrDefault();
    }

    partial void OnSearchTextChanged(string value) => RefreshFilter();

    private void RefreshFilter()
    {
        FilteredPresets.Clear();
        string q = SearchText.Trim();
        foreach (var p in Presets)
        {
            if (string.IsNullOrEmpty(q) ||
                p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.Material.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                FilteredPresets.Add(p);
            }
        }
    }

    [RelayCommand]
    private void NewPreset()
    {
        var p = new CuttingPreset { Name = "New Material Preset" };
        Presets.Add(p);
        RefreshFilter();
        SelectedPreset = p;
    }

    [RelayCommand]
    private void DuplicatePreset()
    {
        if (SelectedPreset == null) return;
        var copy = SelectedPreset.Clone();
        copy.Id = Guid.NewGuid();
        copy.Name += " (Copy)";
        Presets.Add(copy);
        RefreshFilter();
        SelectedPreset = copy;
    }

    [RelayCommand]
    private void DeletePreset()
    {
        if (SelectedPreset == null) return;
        Presets.Remove(SelectedPreset);
        RefreshFilter();
        SelectedPreset = FilteredPresets.FirstOrDefault();
    }

    [RelayCommand]
    private void SaveAll()
    {
        _store.SaveCuttingPresets(Presets);
    }

    [RelayCommand]
    private void ApplyToSelectedLayer()
    {
        if (SelectedPreset == null || _targetLayer == null) return;
        _onBeforeApply?.Invoke();
        SelectedPreset.ApplyTo(_targetLayer);
        SaveAll();
        _onLayerUpdated?.Invoke();
    }

    [RelayCommand]
    private void ImportJson()
    {
        string? path = _dialogs.OpenFile("JSON Files (*.json)|*.json");
        if (string.IsNullOrEmpty(path)) return;
        var imported = JsonStore.ImportPresets(path);
        foreach (var p in imported)
        {
            p.Id = Guid.NewGuid();
            Presets.Add(p);
        }
        RefreshFilter();
        SaveAll();
    }

    [RelayCommand]
    private void ExportJson()
    {
        string? path = _dialogs.SaveFile("JSON Files (*.json)|*.json", ".json", "cutting_presets.json");
        if (string.IsNullOrEmpty(path)) return;
        JsonStore.ExportPresets(path, Presets);
    }
}
