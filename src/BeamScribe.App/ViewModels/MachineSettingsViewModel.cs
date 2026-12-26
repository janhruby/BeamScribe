using System.Collections.ObjectModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.IO;
using System.Text.Json;
using BeamScribe.App.Services;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeamScribe.App.ViewModels;

public partial class MachineProfileEditorViewModel : ObservableValidator
{
    private static readonly string[] FieldOrder =
    [
        nameof(Name),
        nameof(WorkAreaWidthText),
        nameof(WorkAreaHeightText),
        nameof(MaxSValueText),
        nameof(FramePowerPercentText),
        nameof(FrameSpeedMmPerMinText),
        nameof(FirePowerPercentText),
        nameof(CurveToleranceMmText),
        nameof(RxBufferSizeBytesText),
        nameof(StatusPollIntervalMsText),
        nameof(CommandAckTimeoutSecondsText)
    ];

    public MachineProfile Model { get; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileEditorViewModel), nameof(ValidateName))]
    public partial string Name { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileEditorViewModel), nameof(ValidateWorkAreaWidth))]
    public partial string WorkAreaWidthText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileEditorViewModel), nameof(ValidateWorkAreaHeight))]
    public partial string WorkAreaHeightText { get; set; }

    [ObservableProperty] public partial int BaudRate { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileEditorViewModel), nameof(ValidateMaxSValue))]
    public partial string MaxSValueText { get; set; }

    [ObservableProperty] public partial LaserCommandMode LaserCommandMode { get; set; }
    [ObservableProperty] public partial OriginMode DefaultOriginMode { get; set; }
    [ObservableProperty] public partial bool HasHoming { get; set; }
    [ObservableProperty] public partial bool HomeBeforeStart { get; set; }
    [ObservableProperty] public partial bool ReturnToOriginOnFinish { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileEditorViewModel), nameof(ValidateFramePowerPercent))]
    public partial string FramePowerPercentText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileEditorViewModel), nameof(ValidateFrameSpeedMmPerMin))]
    public partial string FrameSpeedMmPerMinText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileEditorViewModel), nameof(ValidateFirePowerPercent))]
    public partial string FirePowerPercentText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileEditorViewModel), nameof(ValidateCurveToleranceMm))]
    public partial string CurveToleranceMmText { get; set; }

    [ObservableProperty] public partial bool AutoConnectOnStartup { get; set; }
    [ObservableProperty] public partial GrblStreamingMode StreamingMode { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileEditorViewModel), nameof(ValidateRxBufferSizeBytes))]
    public partial string RxBufferSizeBytesText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileEditorViewModel), nameof(ValidateStatusPollIntervalMs))]
    public partial string StatusPollIntervalMsText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileEditorViewModel), nameof(ValidateCommandAckTimeoutSeconds))]
    public partial string CommandAckTimeoutSecondsText { get; set; }

    [ObservableProperty] public partial bool PollStatusDuringJob { get; set; }
    [ObservableProperty] public partial bool DtrEnable { get; set; }
    [ObservableProperty] public partial bool RtsEnable { get; set; }
    [ObservableProperty] public partial bool UseCrLfLineEndings { get; set; }
    [ObservableProperty] public partial bool UseCompactGCode { get; set; }

    [ObservableProperty] public partial string NameError { get; set; }
    [ObservableProperty] public partial string WorkAreaWidthError { get; set; }
    [ObservableProperty] public partial string WorkAreaHeightError { get; set; }
    [ObservableProperty] public partial string MaxSValueError { get; set; }
    [ObservableProperty] public partial string FramePowerError { get; set; }
    [ObservableProperty] public partial string FrameSpeedError { get; set; }
    [ObservableProperty] public partial string FirePowerError { get; set; }
    [ObservableProperty] public partial string CurveToleranceError { get; set; }
    [ObservableProperty] public partial string RxBufferSizeError { get; set; }
    [ObservableProperty] public partial string StatusPollIntervalError { get; set; }
    [ObservableProperty] public partial string CommandAckTimeoutError { get; set; }
    [ObservableProperty] public partial string ValidationSummary { get; set; }

    public bool HasValidationErrors => HasErrors;

    public string? FirstInvalidPropertyName =>
        FieldOrder.FirstOrDefault(prop => GetErrors(prop).Any());

    public MachineProfileEditorViewModel(MachineProfile model)
    {
        Model = model;

        Name = model.Name;
        WorkAreaWidthText = model.WorkAreaWidthMm.ToString(CultureInfo.InvariantCulture);
        WorkAreaHeightText = model.WorkAreaHeightMm.ToString(CultureInfo.InvariantCulture);
        BaudRate = model.BaudRate;
        MaxSValueText = model.MaxSValue.ToString(CultureInfo.InvariantCulture);
        LaserCommandMode = model.LaserCommandMode;
        DefaultOriginMode = model.DefaultOriginMode;
        HasHoming = model.HasHoming;
        HomeBeforeStart = model.HomeBeforeStart;
        ReturnToOriginOnFinish = model.ReturnToOriginOnFinish;
        FramePowerPercentText = model.FramePowerPercent.ToString(CultureInfo.InvariantCulture);
        FrameSpeedMmPerMinText = model.FrameSpeedMmPerMin.ToString(CultureInfo.InvariantCulture);
        FirePowerPercentText = model.FirePowerPercent.ToString(CultureInfo.InvariantCulture);
        CurveToleranceMmText = model.CurveToleranceMm.ToString(CultureInfo.InvariantCulture);
        AutoConnectOnStartup = model.AutoConnectOnStartup;
        StreamingMode = model.StreamingMode;
        RxBufferSizeBytesText = model.RxBufferSizeBytes.ToString(CultureInfo.InvariantCulture);
        StatusPollIntervalMsText = model.StatusPollIntervalMs.ToString(CultureInfo.InvariantCulture);
        CommandAckTimeoutSecondsText = model.CommandAckTimeoutSeconds.ToString(CultureInfo.InvariantCulture);
        PollStatusDuringJob = model.PollStatusDuringJob;
        DtrEnable = model.DtrEnable;
        RtsEnable = model.RtsEnable;
        UseCrLfLineEndings = model.UseCrLfLineEndings;
        UseCompactGCode = model.UseCompactGCode;

        NameError = string.Empty;
        WorkAreaWidthError = string.Empty;
        WorkAreaHeightError = string.Empty;
        MaxSValueError = string.Empty;
        FramePowerError = string.Empty;
        FrameSpeedError = string.Empty;
        FirePowerError = string.Empty;
        CurveToleranceError = string.Empty;
        RxBufferSizeError = string.Empty;
        StatusPollIntervalError = string.Empty;
        CommandAckTimeoutError = string.Empty;
        ValidationSummary = string.Empty;

        ErrorsChanged += (_, _) => UpdateErrorProperties();
    }

    partial void OnNameChanged(string value) => RevalidateIfInvalid(value, nameof(Name));
    partial void OnWorkAreaWidthTextChanged(string value) => RevalidateIfInvalid(value, nameof(WorkAreaWidthText));
    partial void OnWorkAreaHeightTextChanged(string value) => RevalidateIfInvalid(value, nameof(WorkAreaHeightText));
    partial void OnMaxSValueTextChanged(string value) => RevalidateIfInvalid(value, nameof(MaxSValueText));
    partial void OnFramePowerPercentTextChanged(string value) => RevalidateIfInvalid(value, nameof(FramePowerPercentText));
    partial void OnFrameSpeedMmPerMinTextChanged(string value) => RevalidateIfInvalid(value, nameof(FrameSpeedMmPerMinText));
    partial void OnFirePowerPercentTextChanged(string value) => RevalidateIfInvalid(value, nameof(FirePowerPercentText));
    partial void OnCurveToleranceMmTextChanged(string value) => RevalidateIfInvalid(value, nameof(CurveToleranceMmText));
    partial void OnRxBufferSizeBytesTextChanged(string value) => RevalidateIfInvalid(value, nameof(RxBufferSizeBytesText));
    partial void OnStatusPollIntervalMsTextChanged(string value) => RevalidateIfInvalid(value, nameof(StatusPollIntervalMsText));
    partial void OnCommandAckTimeoutSecondsTextChanged(string value) => RevalidateIfInvalid(value, nameof(CommandAckTimeoutSecondsText));

    public void ValidateField(string propertyName)
    {
        switch (propertyName)
        {
            case nameof(Name): ValidateProperty(Name, nameof(Name)); break;
            case nameof(WorkAreaWidthText): ValidateProperty(WorkAreaWidthText, nameof(WorkAreaWidthText)); break;
            case nameof(WorkAreaHeightText): ValidateProperty(WorkAreaHeightText, nameof(WorkAreaHeightText)); break;
            case nameof(MaxSValueText): ValidateProperty(MaxSValueText, nameof(MaxSValueText)); break;
            case nameof(FramePowerPercentText): ValidateProperty(FramePowerPercentText, nameof(FramePowerPercentText)); break;
            case nameof(FrameSpeedMmPerMinText): ValidateProperty(FrameSpeedMmPerMinText, nameof(FrameSpeedMmPerMinText)); break;
            case nameof(FirePowerPercentText): ValidateProperty(FirePowerPercentText, nameof(FirePowerPercentText)); break;
            case nameof(CurveToleranceMmText): ValidateProperty(CurveToleranceMmText, nameof(CurveToleranceMmText)); break;
            case nameof(RxBufferSizeBytesText): ValidateProperty(RxBufferSizeBytesText, nameof(RxBufferSizeBytesText)); break;
            case nameof(StatusPollIntervalMsText): ValidateProperty(StatusPollIntervalMsText, nameof(StatusPollIntervalMsText)); break;
            case nameof(CommandAckTimeoutSecondsText): ValidateProperty(CommandAckTimeoutSecondsText, nameof(CommandAckTimeoutSecondsText)); break;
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
        Model.WorkAreaWidthMm = ParseDoubleOrDefault(WorkAreaWidthText, Model.WorkAreaWidthMm);
        Model.WorkAreaHeightMm = ParseDoubleOrDefault(WorkAreaHeightText, Model.WorkAreaHeightMm);
        Model.BaudRate = BaudRate;
        Model.MaxSValue = ParseIntOrDefault(MaxSValueText, Model.MaxSValue);
        Model.LaserCommandMode = LaserCommandMode;
        Model.DefaultOriginMode = DefaultOriginMode;
        Model.HasHoming = HasHoming;
        Model.HomeBeforeStart = HomeBeforeStart;
        Model.ReturnToOriginOnFinish = ReturnToOriginOnFinish;
        Model.FramePowerPercent = ParseDoubleOrDefault(FramePowerPercentText, Model.FramePowerPercent);
        Model.FrameSpeedMmPerMin = ParseDoubleOrDefault(FrameSpeedMmPerMinText, Model.FrameSpeedMmPerMin);
        Model.FirePowerPercent = ParseDoubleOrDefault(FirePowerPercentText, Model.FirePowerPercent);
        Model.CurveToleranceMm = ParseDoubleOrDefault(CurveToleranceMmText, Model.CurveToleranceMm);
        Model.AutoConnectOnStartup = AutoConnectOnStartup;
        Model.StreamingMode = StreamingMode;
        Model.RxBufferSizeBytes = ParseIntOrDefault(RxBufferSizeBytesText, Model.RxBufferSizeBytes);
        Model.StatusPollIntervalMs = ParseIntOrDefault(StatusPollIntervalMsText, Model.StatusPollIntervalMs);
        Model.CommandAckTimeoutSeconds = ParseIntOrDefault(CommandAckTimeoutSecondsText, Model.CommandAckTimeoutSeconds);
        Model.PollStatusDuringJob = PollStatusDuringJob;
        Model.DtrEnable = DtrEnable;
        Model.RtsEnable = RtsEnable;
        Model.UseCrLfLineEndings = UseCrLfLineEndings;
        Model.UseCompactGCode = UseCompactGCode;
        return true;
    }

    public static ValidationResult? ValidateName(string? value, ValidationContext _) =>
        !string.IsNullOrWhiteSpace(value)
            ? ValidationResult.Success
            : new ValidationResult("Profile Name is required.");

    public static ValidationResult? ValidateWorkAreaWidth(string? value, ValidationContext _) =>
        ValidationParsing.TryParseFiniteDouble(value, out double v) &&
        v is >= MachineProfileLimits.MinWorkAreaMm and <= MachineProfileLimits.MaxWorkAreaMm
            ? ValidationResult.Success
            : new ValidationResult($"Work Area Width must be a number between {MachineProfileLimits.MinWorkAreaMm.ToString(CultureInfo.InvariantCulture)} and {MachineProfileLimits.MaxWorkAreaMm.ToString(CultureInfo.InvariantCulture)} mm.");

    public static ValidationResult? ValidateWorkAreaHeight(string? value, ValidationContext _) =>
        ValidationParsing.TryParseFiniteDouble(value, out double v) &&
        v is >= MachineProfileLimits.MinWorkAreaMm and <= MachineProfileLimits.MaxWorkAreaMm
            ? ValidationResult.Success
            : new ValidationResult($"Work Area Height must be a number between {MachineProfileLimits.MinWorkAreaMm.ToString(CultureInfo.InvariantCulture)} and {MachineProfileLimits.MaxWorkAreaMm.ToString(CultureInfo.InvariantCulture)} mm.");

    public static ValidationResult? ValidateMaxSValue(string? value, ValidationContext _) =>
        ValidationParsing.TryParseInt(value, out int v) &&
        v is >= MachineProfileLimits.MinMaxSValue and <= MachineProfileLimits.MaxMaxSValue
            ? ValidationResult.Success
            : new ValidationResult($"Max Spindle S ($30) must be an integer between {MachineProfileLimits.MinMaxSValue} and {MachineProfileLimits.MaxMaxSValue}.");

    public static ValidationResult? ValidateFramePowerPercent(string? value, ValidationContext _) =>
        ValidationParsing.TryParseFiniteDouble(value, out double v) &&
        v is >= MachineProfileLimits.MinSafetyPowerPercent and <= MachineProfileLimits.MaxSafetyPowerPercent
            ? ValidationResult.Success
            : new ValidationResult($"Frame Power (%) must be a number between {MachineProfileLimits.MinSafetyPowerPercent.ToString(CultureInfo.InvariantCulture)} and {MachineProfileLimits.MaxSafetyPowerPercent.ToString(CultureInfo.InvariantCulture)}.");

    public static ValidationResult? ValidateFrameSpeedMmPerMin(string? value, ValidationContext _) =>
        ValidationParsing.TryParseFiniteDouble(value, out double v) &&
        v is >= MachineProfileLimits.MinFrameSpeedMmPerMin and <= MachineProfileLimits.MaxFrameSpeedMmPerMin
            ? ValidationResult.Success
            : new ValidationResult($"Frame Speed must be a number between {MachineProfileLimits.MinFrameSpeedMmPerMin.ToString(CultureInfo.InvariantCulture)} and {MachineProfileLimits.MaxFrameSpeedMmPerMin.ToString(CultureInfo.InvariantCulture)} mm/min.");

    public static ValidationResult? ValidateFirePowerPercent(string? value, ValidationContext _) =>
        ValidationParsing.TryParseFiniteDouble(value, out double v) &&
        v is >= MachineProfileLimits.MinSafetyPowerPercent and <= MachineProfileLimits.MaxSafetyPowerPercent
            ? ValidationResult.Success
            : new ValidationResult($"Fire Focus Power (%) must be a number between {MachineProfileLimits.MinSafetyPowerPercent.ToString(CultureInfo.InvariantCulture)} and {MachineProfileLimits.MaxSafetyPowerPercent.ToString(CultureInfo.InvariantCulture)}.");

    public static ValidationResult? ValidateCurveToleranceMm(string? value, ValidationContext _) =>
        ValidationParsing.TryParseFiniteDouble(value, out double v) &&
        v is >= MachineProfileLimits.MinCurveToleranceMm and <= MachineProfileLimits.MaxCurveToleranceMm
            ? ValidationResult.Success
            : new ValidationResult($"Curve Tolerance must be a number between {MachineProfileLimits.MinCurveToleranceMm.ToString(CultureInfo.InvariantCulture)} and {MachineProfileLimits.MaxCurveToleranceMm.ToString(CultureInfo.InvariantCulture)} mm.");

    public static ValidationResult? ValidateRxBufferSizeBytes(string? value, ValidationContext _) =>
        ValidationParsing.TryParseInt(value, out int v) &&
        v is >= MachineProfileLimits.MinRxBufferSizeBytes and <= MachineProfileLimits.MaxRxBufferSizeBytes
            ? ValidationResult.Success
            : new ValidationResult($"RX Buffer Size must be an integer between {MachineProfileLimits.MinRxBufferSizeBytes} and {MachineProfileLimits.MaxRxBufferSizeBytes} bytes.");

    public static ValidationResult? ValidateStatusPollIntervalMs(string? value, ValidationContext _) =>
        ValidationParsing.TryParseInt(value, out int v) &&
        (v == 0 || v is >= MachineProfileLimits.MinStatusPollIntervalMs and <= MachineProfileLimits.MaxStatusPollIntervalMs)
            ? ValidationResult.Success
            : new ValidationResult($"Status Poll Interval must be 0 (disabled) or an integer between {MachineProfileLimits.MinStatusPollIntervalMs} and {MachineProfileLimits.MaxStatusPollIntervalMs} ms.");

    public static ValidationResult? ValidateCommandAckTimeoutSeconds(string? value, ValidationContext _) =>
        ValidationParsing.TryParseInt(value, out int v) &&
        (v == 0 || v is >= MachineProfileLimits.MinCommandAckTimeoutSeconds and <= MachineProfileLimits.MaxCommandAckTimeoutSeconds)
            ? ValidationResult.Success
            : new ValidationResult($"Command ACK Timeout must be 0 (disabled) or an integer between {MachineProfileLimits.MinCommandAckTimeoutSeconds} and {MachineProfileLimits.MaxCommandAckTimeoutSeconds} s.");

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
        WorkAreaWidthError = GetFirstError(nameof(WorkAreaWidthText));
        WorkAreaHeightError = GetFirstError(nameof(WorkAreaHeightText));
        MaxSValueError = GetFirstError(nameof(MaxSValueText));
        FramePowerError = GetFirstError(nameof(FramePowerPercentText));
        FrameSpeedError = GetFirstError(nameof(FrameSpeedMmPerMinText));
        FirePowerError = GetFirstError(nameof(FirePowerPercentText));
        CurveToleranceError = GetFirstError(nameof(CurveToleranceMmText));
        RxBufferSizeError = GetFirstError(nameof(RxBufferSizeBytesText));
        StatusPollIntervalError = GetFirstError(nameof(StatusPollIntervalMsText));
        CommandAckTimeoutError = GetFirstError(nameof(CommandAckTimeoutSecondsText));

        var messages = new[]
        {
            NameError,
            WorkAreaWidthError,
            WorkAreaHeightError,
            MaxSValueError,
            FramePowerError,
            FrameSpeedError,
            FirePowerError,
            CurveToleranceError,
            RxBufferSizeError,
            StatusPollIntervalError,
            CommandAckTimeoutError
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

public partial class MachineSettingsViewModel : ObservableObject
{
    private readonly JsonStore _store;
    private readonly IDialogService _dialogs;
    private readonly Dictionary<Guid, MachineProfileEditorViewModel> _editors = new();

    public ObservableCollection<MachineProfile> Profiles { get; } = new();

    [ObservableProperty] public partial MachineProfile? SelectedProfile { get; set; }
    [ObservableProperty] public partial MachineProfileEditorViewModel? SelectedProfileEditor { get; set; }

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
        _editors.Remove(SelectedProfile.Id);
        Profiles.Remove(SelectedProfile);
        SelectedProfile = Profiles.FirstOrDefault();
    }

    [RelayCommand]
    private void ImportJson()
    {
        string? path = _dialogs.OpenFile("JSON Files (*.json)|*.json");
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            var list = JsonStore.ImportMachineProfiles(path);
            foreach (var p in list)
            {
                if (p is null) continue;
                p.Id = Guid.NewGuid();
                Profiles.Add(p);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _dialogs.ShowError($"Failed to import machine profiles: {ex.Message}", "Import Error");
        }
    }

    [RelayCommand]
    private void ExportJson()
    {
        string? path = _dialogs.SaveFile("JSON Files (*.json)|*.json", ".json", "machine_profiles.json");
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

    public bool SaveAll() => TrySaveAll();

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
