using System.Collections.ObjectModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.IO;
using System.Text.Json;
using BeamScribe.App.Services;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeamScribe.App.ViewModels;

public partial class CuttingPresetEditorViewModel : ValidatedViewModelBase
{
    private static readonly string[] FieldOrder =
    [
        nameof(Name),
        nameof(ThicknessMmText),
        nameof(SpeedMmPerMinText),
        nameof(PowerPercentText),
        nameof(PassesText),
        nameof(HatchIntervalMmText),
        nameof(HatchAngleDegText),
        nameof(OverscanMmText),
        nameof(KerfOffsetMmText),
        nameof(DashLengthMmText),
        nameof(DashGapMmText)
    ];

    public CuttingPreset Model { get; }

    [ObservableProperty]
    [CustomValidation(typeof(CuttingPresetEditorViewModel), nameof(ValidateName))]
    public partial string Name { get; set; }

    [ObservableProperty] public partial string Material { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(CuttingPresetEditorViewModel), nameof(ValidateThicknessMm))]
    public partial string ThicknessMmText { get; set; }

    [ObservableProperty] public partial LaserOperationMode Mode { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(CuttingPresetEditorViewModel), nameof(ValidateSpeedMmPerMin))]
    public partial string SpeedMmPerMinText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(CuttingPresetEditorViewModel), nameof(ValidatePowerPercent))]
    public partial string PowerPercentText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(CuttingPresetEditorViewModel), nameof(ValidatePasses))]
    public partial string PassesText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(CuttingPresetEditorViewModel), nameof(ValidateHatchIntervalMm))]
    public partial string HatchIntervalMmText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(CuttingPresetEditorViewModel), nameof(ValidateHatchAngleDeg))]
    public partial string HatchAngleDegText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(CuttingPresetEditorViewModel), nameof(ValidateOverscanMm))]
    public partial string OverscanMmText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(CuttingPresetEditorViewModel), nameof(ValidateKerfOffsetMm))]
    public partial string KerfOffsetMmText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(CuttingPresetEditorViewModel), nameof(ValidateDashLengthMm))]
    public partial string DashLengthMmText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(CuttingPresetEditorViewModel), nameof(ValidateDashGapMm))]
    public partial string DashGapMmText { get; set; }

    [ObservableProperty] public partial AirAssistMode AirAssistMode { get; set; }
    [ObservableProperty] public partial string Notes { get; set; }

    [ObservableProperty] public partial string NameError { get; set; }
    [ObservableProperty] public partial string ThicknessError { get; set; }
    [ObservableProperty] public partial string SpeedError { get; set; }
    [ObservableProperty] public partial string PowerError { get; set; }
    [ObservableProperty] public partial string PassesError { get; set; }
    [ObservableProperty] public partial string HatchIntervalError { get; set; }
    [ObservableProperty] public partial string HatchAngleError { get; set; }
    [ObservableProperty] public partial string OverscanError { get; set; }
    [ObservableProperty] public partial string KerfOffsetError { get; set; }
    [ObservableProperty] public partial string DashLengthError { get; set; }
    [ObservableProperty] public partial string DashGapError { get; set; }

    protected override IReadOnlyList<string> ValidationFieldOrder => FieldOrder;

    public CuttingPresetEditorViewModel(CuttingPreset model)
    {
        Model = model;

        Name = model.Name;
        Material = model.Material;
        ThicknessMmText = model.ThicknessMm.ToString(CultureInfo.InvariantCulture);
        Mode = model.Mode;
        SpeedMmPerMinText = model.SpeedMmPerMin.ToString(CultureInfo.InvariantCulture);
        PowerPercentText = model.PowerPercent.ToString(CultureInfo.InvariantCulture);
        PassesText = model.Passes.ToString(CultureInfo.InvariantCulture);
        HatchIntervalMmText = model.HatchIntervalMm.ToString(CultureInfo.InvariantCulture);
        HatchAngleDegText = model.HatchAngleDeg.ToString(CultureInfo.InvariantCulture);
        OverscanMmText = model.OverscanMm.ToString(CultureInfo.InvariantCulture);
        KerfOffsetMmText = model.KerfOffsetMm.ToString(CultureInfo.InvariantCulture);
        DashLengthMmText = model.DashLengthMm.ToString(CultureInfo.InvariantCulture);
        DashGapMmText = model.DashGapMm.ToString(CultureInfo.InvariantCulture);
        AirAssistMode = model.AirAssistMode;
        Notes = model.Notes;

        NameError = string.Empty;
        ThicknessError = string.Empty;
        SpeedError = string.Empty;
        PowerError = string.Empty;
        PassesError = string.Empty;
        HatchIntervalError = string.Empty;
        HatchAngleError = string.Empty;
        OverscanError = string.Empty;
        KerfOffsetError = string.Empty;
        DashLengthError = string.Empty;
        DashGapError = string.Empty;
    }

    partial void OnNameChanged(string value) => RevalidateIfInvalid(value, nameof(Name));
    partial void OnThicknessMmTextChanged(string value) => RevalidateIfInvalid(value, nameof(ThicknessMmText));
    partial void OnSpeedMmPerMinTextChanged(string value) => RevalidateIfInvalid(value, nameof(SpeedMmPerMinText));
    partial void OnPowerPercentTextChanged(string value) => RevalidateIfInvalid(value, nameof(PowerPercentText));
    partial void OnPassesTextChanged(string value) => RevalidateIfInvalid(value, nameof(PassesText));
    partial void OnHatchIntervalMmTextChanged(string value) => RevalidateIfInvalid(value, nameof(HatchIntervalMmText));
    partial void OnHatchAngleDegTextChanged(string value) => RevalidateIfInvalid(value, nameof(HatchAngleDegText));
    partial void OnOverscanMmTextChanged(string value) => RevalidateIfInvalid(value, nameof(OverscanMmText));
    partial void OnKerfOffsetMmTextChanged(string value) => RevalidateIfInvalid(value, nameof(KerfOffsetMmText));
    partial void OnDashLengthMmTextChanged(string value) => RevalidateIfInvalid(value, nameof(DashLengthMmText));
    partial void OnDashGapMmTextChanged(string value) => RevalidateIfInvalid(value, nameof(DashGapMmText));

    public void ValidateField(string propertyName)
    {
        switch (propertyName)
        {
            case nameof(Name): ValidateProperty(Name, nameof(Name)); break;
            case nameof(ThicknessMmText): ValidateProperty(ThicknessMmText, nameof(ThicknessMmText)); break;
            case nameof(SpeedMmPerMinText): ValidateProperty(SpeedMmPerMinText, nameof(SpeedMmPerMinText)); break;
            case nameof(PowerPercentText): ValidateProperty(PowerPercentText, nameof(PowerPercentText)); break;
            case nameof(PassesText): ValidateProperty(PassesText, nameof(PassesText)); break;
            case nameof(HatchIntervalMmText): ValidateProperty(HatchIntervalMmText, nameof(HatchIntervalMmText)); break;
            case nameof(HatchAngleDegText): ValidateProperty(HatchAngleDegText, nameof(HatchAngleDegText)); break;
            case nameof(OverscanMmText): ValidateProperty(OverscanMmText, nameof(OverscanMmText)); break;
            case nameof(KerfOffsetMmText): ValidateProperty(KerfOffsetMmText, nameof(KerfOffsetMmText)); break;
            case nameof(DashLengthMmText): ValidateProperty(DashLengthMmText, nameof(DashLengthMmText)); break;
            case nameof(DashGapMmText): ValidateProperty(DashGapMmText, nameof(DashGapMmText)); break;
        }
    }

    public bool ApplyToModel()
    {
        if (!ValidateAll())
        {
            return false;
        }

        Model.Name = Name.Trim();
        Model.Material = Material ?? string.Empty;
        Model.ThicknessMm = ValidationParsing.ParseDoubleOrDefault(ThicknessMmText, Model.ThicknessMm);
        Model.Mode = Mode;
        Model.SpeedMmPerMin = ValidationParsing.ParseDoubleOrDefault(SpeedMmPerMinText, Model.SpeedMmPerMin);
        Model.PowerPercent = ValidationParsing.ParseDoubleOrDefault(PowerPercentText, Model.PowerPercent);
        Model.Passes = ValidationParsing.ParseIntOrDefault(PassesText, Model.Passes);
        Model.HatchIntervalMm = ValidationParsing.ParseDoubleOrDefault(HatchIntervalMmText, Model.HatchIntervalMm);
        Model.HatchAngleDeg = ValidationParsing.ParseDoubleOrDefault(HatchAngleDegText, Model.HatchAngleDeg);
        Model.OverscanMm = ValidationParsing.ParseDoubleOrDefault(OverscanMmText, Model.OverscanMm);
        Model.KerfOffsetMm = ValidationParsing.ParseDoubleOrDefault(KerfOffsetMmText, Model.KerfOffsetMm);
        Model.DashLengthMm = ValidationParsing.ParseDoubleOrDefault(DashLengthMmText, Model.DashLengthMm);
        Model.DashGapMm = ValidationParsing.ParseDoubleOrDefault(DashGapMmText, Model.DashGapMm);
        Model.AirAssistMode = AirAssistMode;
        Model.Notes = Notes ?? string.Empty;
        return true;
    }

    public static ValidationResult? ValidateName(string? value, ValidationContext _) =>
        !string.IsNullOrWhiteSpace(value)
            ? ValidationResult.Success
            : new ValidationResult("Preset Name is required.");

    public static ValidationResult? ValidateThicknessMm(string? value, ValidationContext _) =>
        ValidationParsing.ValidateDoubleRange(value, ToolpathLimits.MinThicknessMm, ToolpathLimits.MaxThicknessMm, "Thickness", "mm");

    public static ValidationResult? ValidateSpeedMmPerMin(string? value, ValidationContext _) =>
        ValidationParsing.ValidateDoubleRange(value, ToolpathLimits.MinSpeedMmPerMin, ToolpathLimits.DefaultMaxSpeedMmPerMin, "Speed", "mm/min");

    public static ValidationResult? ValidatePowerPercent(string? value, ValidationContext _) =>
        ValidationParsing.ValidateDoubleRange(value, ToolpathLimits.MinPowerPercent, ToolpathLimits.MaxPowerPercent, "Power (%)");

    public static ValidationResult? ValidatePasses(string? value, ValidationContext _) =>
        ValidationParsing.ValidateIntRange(value, ToolpathLimits.MinPasses, ToolpathLimits.DefaultMaxPasses, "Passes");

    public static ValidationResult? ValidateHatchIntervalMm(string? value, ValidationContext _) =>
        ValidationParsing.ValidateDoubleRange(value, ToolpathLimits.MinHatchIntervalMm, ToolpathLimits.DefaultMaxHatchIntervalMm, "Hatch Interval", "mm");

    public static ValidationResult? ValidateHatchAngleDeg(string? value, ValidationContext _) =>
        ValidationParsing.ValidateDoubleRange(value, ToolpathLimits.MinHatchAngleDeg, ToolpathLimits.MaxHatchAngleDeg, "Hatch Angle", "degrees");

    public static ValidationResult? ValidateOverscanMm(string? value, ValidationContext _) =>
        ValidationParsing.ValidateDoubleRange(value, ToolpathLimits.MinOverscanMm, ToolpathLimits.DefaultMaxOverscanMm, "Overscan", "mm");

    public static ValidationResult? ValidateKerfOffsetMm(string? value, ValidationContext _) =>
        ValidationParsing.ValidateDoubleRange(value, -ToolpathLimits.DefaultMaxKerfOffsetMm, ToolpathLimits.DefaultMaxKerfOffsetMm, "Kerf Offset", "mm");

    public static ValidationResult? ValidateDashLengthMm(string? value, ValidationContext _) =>
        ValidationParsing.ValidateDoubleRange(value, ToolpathLimits.MinDashLengthMm, ToolpathLimits.DefaultMaxDashLengthMm, "Dash Length", "mm");

    public static ValidationResult? ValidateDashGapMm(string? value, ValidationContext _) =>
        ValidationParsing.ValidateDoubleRange(value, ToolpathLimits.MinDashGapMm, ToolpathLimits.DefaultMaxDashGapMm, "Dash Gap", "mm");

    protected override void UpdateFieldErrorProperties()
    {
        NameError = GetFirstError(nameof(Name));
        ThicknessError = GetFirstError(nameof(ThicknessMmText));
        SpeedError = GetFirstError(nameof(SpeedMmPerMinText));
        PowerError = GetFirstError(nameof(PowerPercentText));
        PassesError = GetFirstError(nameof(PassesText));
        HatchIntervalError = GetFirstError(nameof(HatchIntervalMmText));
        HatchAngleError = GetFirstError(nameof(HatchAngleDegText));
        OverscanError = GetFirstError(nameof(OverscanMmText));
        KerfOffsetError = GetFirstError(nameof(KerfOffsetMmText));
        DashLengthError = GetFirstError(nameof(DashLengthMmText));
        DashGapError = GetFirstError(nameof(DashGapMmText));
    }
}

public partial class PresetsViewModel : ObservableObject
{
    private readonly JsonStore _store;
    private readonly LaserLayer? _targetLayer;
    private readonly IDialogService _dialogs;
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
        if (!_dialogs.ConfirmWarning(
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
        if (SelectedPreset == null || _targetLayer == null)
        {
            return false;
        }

        if (!TrySaveAll())
        {
            return false;
        }

        _onBeforeApply?.Invoke();
        SelectedPreset.ApplyTo(_targetLayer);
        _onLayerUpdated?.Invoke();
        return true;
    }

    [RelayCommand]
    private void ImportJson()
    {
        string? path = _dialogs.OpenFile("JSON Files (*.json)|*.json");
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
            _dialogs.ShowError($"Failed to import cutting presets: {ex.Message}", "Import Error");
        }
    }

    [RelayCommand]
    private void ExportJson()
    {
        string? path = _dialogs.SaveFile("JSON Files (*.json)|*.json", ".json", "cutting_presets.json");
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
