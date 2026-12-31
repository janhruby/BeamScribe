using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using BeamScribe.App.Services;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeamScribe.App.ViewModels;

public partial class PresetsViewModel : ObservableObject
{
    private readonly IJsonStore _store;
    private readonly LaserLayer? _targetLayer;
    private readonly IUserPromptService _prompts;
    private readonly IFileDialogService _fileDialogs;
    private readonly Action? _onBeforeApply;
    private readonly Action? _onLayerUpdated;
    private readonly Dictionary<Guid, CuttingPresetEditorViewModel> _editors = new();

    public ObservableCollection<CuttingPreset> Presets { get; } = new();
    public ObservableCollection<CuttingPreset> FilteredPresets { get; } = new();

    [ObservableProperty] public partial CuttingPreset? SelectedPreset { get; set; }
    [ObservableProperty] public partial CuttingPresetEditorViewModel? SelectedPresetEditor { get; set; }
    [ObservableProperty] public partial string SearchText { get; set; }

    public Array OperationModes => Enum.GetValues<LaserOperationMode>();
    public Array AirAssistModes => Enum.GetValues<AirAssistMode>();

    public PresetsViewModel(IJsonStore store, LaserLayer? targetLayer, Action? onLayerUpdated, IDialogService dialogs, Action? onBeforeApply = null)
        : this(store, targetLayer, onLayerUpdated, dialogs, dialogs, onBeforeApply)
    {
    }

    public PresetsViewModel(IJsonStore store, LaserLayer? targetLayer, Action? onLayerUpdated, IUserPromptService prompts, IFileDialogService fileDialogs, Action? onBeforeApply = null)
    {
        _store = store;
        _targetLayer = targetLayer;
        _prompts = prompts;
        _fileDialogs = fileDialogs;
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

    partial void OnSelectedPresetChanged(CuttingPreset? value)
    {
        SelectedPresetEditor = value is null ? null : GetOrCreateEditor(value);
    }

    partial void OnSearchTextChanged(string value) => RefreshFilter();

    private void RefreshFilter()
    {
        FilteredPresets.Clear();
        string q = SearchText.Trim();
        foreach (var p in Presets)
        {
            if (p is null) continue;
            if (string.IsNullOrEmpty(q) ||
                (p.Name ?? string.Empty).Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (p.Material ?? string.Empty).Contains(q, StringComparison.OrdinalIgnoreCase))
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
        if (SelectedPresetEditor is not null && !SelectedPresetEditor.HasErrors)
        {
            SelectedPresetEditor.ApplyToModel();
        }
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
        string presetName = string.IsNullOrWhiteSpace(SelectedPreset.Name) ? "this preset" : SelectedPreset.Name;
        if (!_prompts.ConfirmWarning(
                $"Delete material preset \"{presetName}\"?\n\nThis action cannot be undone.",
                "Delete Preset"))
        {
            return;
        }

        _editors.Remove(SelectedPreset.Id);
        Presets.Remove(SelectedPreset);
        RefreshFilter();
        SelectedPreset = FilteredPresets.FirstOrDefault();
    }

    public bool TrySaveAll()
    {
        if (SelectedPresetEditor is not null && !SelectedPresetEditor.ValidateAll())
        {
            return false;
        }

        foreach (var preset in Presets)
        {
            if (_editors.TryGetValue(preset.Id, out var editor) && !editor.ValidateAll())
            {
                if (!FilteredPresets.Contains(preset))
                {
                    SearchText = string.Empty;
                }
                SelectedPreset = preset;
                return false;
            }
        }

        foreach (var preset in Presets)
        {
            if (_editors.TryGetValue(preset.Id, out var editor))
            {
                editor.ApplyToModel();
            }
        }

        _store.SaveCuttingPresets(Presets);
        return true;
    }

    public bool TryApplyToSelectedLayer()
    {
        if (SelectedPreset == null || _targetLayer == null) return false;
        if (!TrySaveAll()) return false;

        _onBeforeApply?.Invoke();
        SelectedPreset.ApplyTo(_targetLayer);
        _onLayerUpdated?.Invoke();
        return true;
    }

    [RelayCommand]
    private void ImportJson()
    {
        string? path = _fileDialogs.OpenFile("JSON Files (*.json)|*.json");
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            var imported = JsonStore.ImportPresets(path);
            foreach (var p in imported)
            {
                if (p is null) continue;
                p.Id = Guid.NewGuid();
                Presets.Add(p);
            }
            RefreshFilter();
            TrySaveAll();
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _prompts.ShowError($"Failed to import cutting presets: {ex.Message}", "Import Error");
        }
    }

    [RelayCommand]
    private void ExportJson()
    {
        string? path = _fileDialogs.SaveFile("JSON Files (*.json)|*.json", ".json", "cutting_presets.json");
        if (string.IsNullOrEmpty(path)) return;
        CommitValidEditors();
        JsonStore.ExportPresets(path, Presets);
    }

    private CuttingPresetEditorViewModel GetOrCreateEditor(CuttingPreset preset)
    {
        if (!_editors.TryGetValue(preset.Id, out var editor))
        {
            editor = new CuttingPresetEditorViewModel(preset);
            _editors[preset.Id] = editor;
        }
        return editor;
    }

    private void CommitValidEditors()
    {
        foreach (var preset in Presets)
        {
            if (_editors.TryGetValue(preset.Id, out var editor) && !editor.HasErrors)
            {
                editor.ApplyToModel();
            }
        }
    }
}
