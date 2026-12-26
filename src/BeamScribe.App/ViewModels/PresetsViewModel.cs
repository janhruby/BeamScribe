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

public partial class CuttingPresetEditorViewModel : ObservableValidator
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
    [ObservableProperty] public partial string ValidationSummary { get; set; }

    public bool HasValidationErrors => HasErrors;

    public string? FirstInvalidPropertyName =>
        FieldOrder.FirstOrDefault(prop => GetErrors(prop).Any());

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
        ValidationSummary = string.Empty;

        ErrorsChanged += (_, _) => UpdateErrorProperties();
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

    public bool ValidateAll()
    {
        ValidateAllProperties();
        UpdateErrorProperties();
        return !HasErrors;
    }

    public bool ApplyToModel()
    {
        if (!ValidateAll())
        {
            return false;
        }

        Model.Name = Name.Trim();
        Model.Material = Material ?? string.Empty;
        Model.ThicknessMm = ParseDoubleOrDefault(ThicknessMmText, Model.ThicknessMm);
        Model.Mode = Mode;
        Model.SpeedMmPerMin = ParseDoubleOrDefault(SpeedMmPerMinText, Model.SpeedMmPerMin);
        Model.PowerPercent = ParseDoubleOrDefault(PowerPercentText, Model.PowerPercent);
        Model.Passes = ParseIntOrDefault(PassesText, Model.Passes);
        Model.HatchIntervalMm = ParseDoubleOrDefault(HatchIntervalMmText, Model.HatchIntervalMm);
        Model.HatchAngleDeg = ParseDoubleOrDefault(HatchAngleDegText, Model.HatchAngleDeg);
        Model.OverscanMm = ParseDoubleOrDefault(OverscanMmText, Model.OverscanMm);
        Model.KerfOffsetMm = ParseDoubleOrDefault(KerfOffsetMmText, Model.KerfOffsetMm);
        Model.DashLengthMm = ParseDoubleOrDefault(DashLengthMmText, Model.DashLengthMm);
        Model.DashGapMm = ParseDoubleOrDefault(DashGapMmText, Model.DashGapMm);
        Model.Notes = Notes ?? string.Empty;
        return true;
    }

    public static ValidationResult? ValidateName(string? value, ValidationContext _) =>
        !string.IsNullOrWhiteSpace(value)
            ? ValidationResult.Success
            : new ValidationResult("Preset Name is required.");

    public static ValidationResult? ValidateThicknessMm(string? value, ValidationContext _) =>
        ValidationParsing.TryParseFiniteDouble(value, out double v) &&
        v is >= ToolpathLimits.MinThicknessMm and <= ToolpathLimits.MaxThicknessMm
            ? ValidationResult.Success
            : new ValidationResult($"Thickness must be a number between {ToolpathLimits.MinThicknessMm.ToString(CultureInfo.InvariantCulture)} and {ToolpathLimits.MaxThicknessMm.ToString(CultureInfo.InvariantCulture)} mm.");

    public static ValidationResult? ValidateSpeedMmPerMin(string? value, ValidationContext _) =>
        ValidationParsing.TryParseFiniteDouble(value, out double v) &&
        v is >= ToolpathLimits.MinSpeedMmPerMin and <= ToolpathLimits.DefaultMaxSpeedMmPerMin
            ? ValidationResult.Success
            : new ValidationResult($"Speed must be a number between {ToolpathLimits.MinSpeedMmPerMin.ToString(CultureInfo.InvariantCulture)} and {ToolpathLimits.DefaultMaxSpeedMmPerMin.ToString(CultureInfo.InvariantCulture)} mm/min.");

    public static ValidationResult? ValidatePowerPercent(string? value, ValidationContext _) =>
        ValidationParsing.TryParseFiniteDouble(value, out double v) &&
        v is >= ToolpathLimits.MinPowerPercent and <= ToolpathLimits.MaxPowerPercent
            ? ValidationResult.Success
            : new ValidationResult($"Power (%) must be a number between {ToolpathLimits.MinPowerPercent.ToString(CultureInfo.InvariantCulture)} and {ToolpathLimits.MaxPowerPercent.ToString(CultureInfo.InvariantCulture)}.");

    public static ValidationResult? ValidatePasses(string? value, ValidationContext _) =>
        ValidationParsing.TryParseInt(value, out int v) && v is >= ToolpathLimits.MinPasses and <= ToolpathLimits.DefaultMaxPasses
            ? ValidationResult.Success
            : new ValidationResult($"Passes must be an integer between {ToolpathLimits.MinPasses} and {ToolpathLimits.DefaultMaxPasses}.");

    public static ValidationResult? ValidateHatchIntervalMm(string? value, ValidationContext _) =>
        ValidationParsing.TryParseFiniteDouble(value, out double v) && v is >= ToolpathLimits.MinHatchIntervalMm and <= ToolpathLimits.DefaultMaxHatchIntervalMm
            ? ValidationResult.Success
            : new ValidationResult($"Hatch Interval must be a number between {ToolpathLimits.MinHatchIntervalMm.ToString(CultureInfo.InvariantCulture)} and {ToolpathLimits.DefaultMaxHatchIntervalMm.ToString(CultureInfo.InvariantCulture)} mm.");

    public static ValidationResult? ValidateHatchAngleDeg(string? value, ValidationContext _) =>
        ValidationParsing.TryParseFiniteDouble(value, out double v) &&
        v is >= ToolpathLimits.MinHatchAngleDeg and <= ToolpathLimits.MaxHatchAngleDeg
            ? ValidationResult.Success
            : new ValidationResult($"Hatch Angle must be a number between {ToolpathLimits.MinHatchAngleDeg.ToString(CultureInfo.InvariantCulture)} and {ToolpathLimits.MaxHatchAngleDeg.ToString(CultureInfo.InvariantCulture)} degrees.");

    public static ValidationResult? ValidateOverscanMm(string? value, ValidationContext _) =>
        ValidationParsing.TryParseFiniteDouble(value, out double v) && v is >= ToolpathLimits.MinOverscanMm and <= ToolpathLimits.DefaultMaxOverscanMm
            ? ValidationResult.Success
            : new ValidationResult($"Overscan must be a number between {ToolpathLimits.MinOverscanMm.ToString(CultureInfo.InvariantCulture)} and {ToolpathLimits.DefaultMaxOverscanMm.ToString(CultureInfo.InvariantCulture)} mm.");

    public static ValidationResult? ValidateKerfOffsetMm(string? value, ValidationContext _) =>
        ValidationParsing.TryParseFiniteDouble(value, out double v) && v is >= -ToolpathLimits.DefaultMaxKerfOffsetMm and <= ToolpathLimits.DefaultMaxKerfOffsetMm
            ? ValidationResult.Success
            : new ValidationResult($"Kerf Offset must be a number between -{ToolpathLimits.DefaultMaxKerfOffsetMm.ToString(CultureInfo.InvariantCulture)} and {ToolpathLimits.DefaultMaxKerfOffsetMm.ToString(CultureInfo.InvariantCulture)} mm.");

    public static ValidationResult? ValidateDashLengthMm(string? value, ValidationContext _) =>
        ValidationParsing.TryParseFiniteDouble(value, out double v) && v is >= ToolpathLimits.MinDashLengthMm and <= ToolpathLimits.DefaultMaxDashLengthMm
            ? ValidationResult.Success
            : new ValidationResult($"Dash Length must be a number between {ToolpathLimits.MinDashLengthMm.ToString(CultureInfo.InvariantCulture)} and {ToolpathLimits.DefaultMaxDashLengthMm.ToString(CultureInfo.InvariantCulture)} mm.");

    public static ValidationResult? ValidateDashGapMm(string? value, ValidationContext _) =>
        ValidationParsing.TryParseFiniteDouble(value, out double v) && v is >= ToolpathLimits.MinDashGapMm and <= ToolpathLimits.DefaultMaxDashGapMm
            ? ValidationResult.Success
            : new ValidationResult($"Dash Gap must be a number between {ToolpathLimits.MinDashGapMm.ToString(CultureInfo.InvariantCulture)} and {ToolpathLimits.DefaultMaxDashGapMm.ToString(CultureInfo.InvariantCulture)} mm.");

    private void RevalidateIfInvalid(string value, string propertyName)
    {
        if (GetErrors(propertyName).Any())
        {
            ValidateProperty(value, propertyName);
        }
    }

    private void UpdateErrorProperties()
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

        var messages = new[]
        {
            NameError,
            ThicknessError,
            SpeedError,
            PowerError,
            PassesError,
            HatchIntervalError,
            HatchAngleError,
            OverscanError,
            KerfOffsetError,
            DashLengthError,
            DashGapError
        }.Where(m => !string.IsNullOrEmpty(m));

        ValidationSummary = string.Join(" ", messages);
        OnPropertyChanged(nameof(HasValidationErrors));
        OnPropertyChanged(nameof(FirstInvalidPropertyName));
    }

    private string GetFirstError(string propertyName) =>
        GetErrors(propertyName).FirstOrDefault()?.ErrorMessage ?? string.Empty;

    private static double ParseDoubleOrDefault(string raw, double fallback) =>
        ValidationParsing.TryParseFiniteDouble(raw, out double v) ? v : fallback;

    private static int ParseIntOrDefault(string raw, int fallback) =>
        ValidationParsing.TryParseInt(raw, out int v) ? v : fallback;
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

    [RelayCommand]
    private void SaveAll() => TrySaveAll();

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
    private void ApplyToSelectedLayer() => TryApplyToSelectedLayer();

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
