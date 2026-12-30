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

public partial class MachineProfileEditorViewModel : ValidatedViewModelBase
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
        nameof(CommandAckTimeoutSecondsText),
        nameof(JobStartGCode),
        nameof(JobEndGCode),
        nameof(JobWebhookUrl),
        nameof(JobWebhookTimeoutSecondsText)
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

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileEditorViewModel), nameof(ValidateJobStartGCode))]
    public partial string JobStartGCode { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileEditorViewModel), nameof(ValidateJobEndGCode))]
    public partial string JobEndGCode { get; set; }

    [ObservableProperty] public partial bool EnableJobWebhooks { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileEditorViewModel), nameof(ValidateJobWebhookUrl))]
    public partial string JobWebhookUrl { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileEditorViewModel), nameof(ValidateJobWebhookTimeoutSeconds))]
    public partial string JobWebhookTimeoutSecondsText { get; set; }

    [ObservableProperty] public partial bool AbortJobOnStartWebhookFailure { get; set; }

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
    [ObservableProperty] public partial string JobStartGCodeError { get; set; }
    [ObservableProperty] public partial string JobEndGCodeError { get; set; }
    [ObservableProperty] public partial string JobWebhookUrlError { get; set; }
    [ObservableProperty] public partial string JobWebhookTimeoutError { get; set; }

    protected override IReadOnlyList<string> ValidationFieldOrder => FieldOrder;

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
        JobStartGCode = model.JobStartGCode;
        JobEndGCode = model.JobEndGCode;
        EnableJobWebhooks = model.EnableJobWebhooks;
        JobWebhookUrl = model.JobWebhookUrl;
        JobWebhookTimeoutSecondsText = model.JobWebhookTimeoutSeconds.ToString(CultureInfo.InvariantCulture);
        AbortJobOnStartWebhookFailure = model.AbortJobOnStartWebhookFailure;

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
        JobStartGCodeError = string.Empty;
        JobEndGCodeError = string.Empty;
        JobWebhookUrlError = string.Empty;
        JobWebhookTimeoutError = string.Empty;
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
    partial void OnJobStartGCodeChanged(string value) => RevalidateIfInvalid(value, nameof(JobStartGCode));
    partial void OnJobEndGCodeChanged(string value) => RevalidateIfInvalid(value, nameof(JobEndGCode));
    partial void OnEnableJobWebhooksChanged(bool value) => RevalidateIfInvalid(JobWebhookUrl, nameof(JobWebhookUrl));
    partial void OnJobWebhookUrlChanged(string value) => RevalidateIfInvalid(value, nameof(JobWebhookUrl));
    partial void OnJobWebhookTimeoutSecondsTextChanged(string value) => RevalidateIfInvalid(value, nameof(JobWebhookTimeoutSecondsText));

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
            case nameof(JobStartGCode): ValidateProperty(JobStartGCode, nameof(JobStartGCode)); break;
            case nameof(JobEndGCode): ValidateProperty(JobEndGCode, nameof(JobEndGCode)); break;
            case nameof(JobWebhookUrl): ValidateProperty(JobWebhookUrl, nameof(JobWebhookUrl)); break;
            case nameof(JobWebhookTimeoutSecondsText): ValidateProperty(JobWebhookTimeoutSecondsText, nameof(JobWebhookTimeoutSecondsText)); break;
        }
    }

    public bool ApplyToModel()
    {
        if (!ValidateAll())
        {
            return false;
        }

        Model.Name = Name.Trim();
        Model.WorkAreaWidthMm = ValidationParsing.ParseDoubleOrDefault(WorkAreaWidthText, Model.WorkAreaWidthMm);
        Model.WorkAreaHeightMm = ValidationParsing.ParseDoubleOrDefault(WorkAreaHeightText, Model.WorkAreaHeightMm);
        Model.BaudRate = BaudRate;
        Model.MaxSValue = ValidationParsing.ParseIntOrDefault(MaxSValueText, Model.MaxSValue);
        Model.LaserCommandMode = LaserCommandMode;
        Model.DefaultOriginMode = DefaultOriginMode;
        Model.HasHoming = HasHoming;
        Model.HomeBeforeStart = HomeBeforeStart;
        Model.ReturnToOriginOnFinish = ReturnToOriginOnFinish;
        Model.FramePowerPercent = ValidationParsing.ParseDoubleOrDefault(FramePowerPercentText, Model.FramePowerPercent);
        Model.FrameSpeedMmPerMin = ValidationParsing.ParseDoubleOrDefault(FrameSpeedMmPerMinText, Model.FrameSpeedMmPerMin);
        Model.FirePowerPercent = ValidationParsing.ParseDoubleOrDefault(FirePowerPercentText, Model.FirePowerPercent);
        Model.CurveToleranceMm = ValidationParsing.ParseDoubleOrDefault(CurveToleranceMmText, Model.CurveToleranceMm);
        Model.AutoConnectOnStartup = AutoConnectOnStartup;
        Model.StreamingMode = StreamingMode;
        Model.RxBufferSizeBytes = ValidationParsing.ParseIntOrDefault(RxBufferSizeBytesText, Model.RxBufferSizeBytes);
        Model.StatusPollIntervalMs = ValidationParsing.ParseIntOrDefault(StatusPollIntervalMsText, Model.StatusPollIntervalMs);
        Model.CommandAckTimeoutSeconds = ValidationParsing.ParseIntOrDefault(CommandAckTimeoutSecondsText, Model.CommandAckTimeoutSeconds);
        Model.PollStatusDuringJob = PollStatusDuringJob;
        Model.DtrEnable = DtrEnable;
        Model.RtsEnable = RtsEnable;
        Model.UseCrLfLineEndings = UseCrLfLineEndings;
        Model.UseCompactGCode = UseCompactGCode;
        Model.JobStartGCode = MachineProfileLimits.SanitizeCustomGCode(JobStartGCode, string.Empty);
        Model.JobEndGCode = MachineProfileLimits.SanitizeCustomGCode(JobEndGCode, string.Empty);
        Model.EnableJobWebhooks = EnableJobWebhooks;
        Model.JobWebhookUrl = MachineProfileLimits.SanitizeWebhookUrl(JobWebhookUrl);
        Model.JobWebhookTimeoutSeconds = ValidationParsing.ParseIntOrDefault(
            JobWebhookTimeoutSecondsText,
            MachineProfileLimits.DefaultWebhookTimeoutSeconds);
        Model.AbortJobOnStartWebhookFailure = AbortJobOnStartWebhookFailure;
        return true;
    }

    public static ValidationResult? ValidateName(string? value, ValidationContext _) =>
        !string.IsNullOrWhiteSpace(value)
            ? ValidationResult.Success
            : new ValidationResult("Profile Name is required.");

    public static ValidationResult? ValidateWorkAreaWidth(string? value, ValidationContext _) =>
        ValidationParsing.ValidateDoubleRange(value, MachineProfileLimits.MinWorkAreaMm, MachineProfileLimits.MaxWorkAreaMm, "Work Area Width", "mm");

    public static ValidationResult? ValidateWorkAreaHeight(string? value, ValidationContext _) =>
        ValidationParsing.ValidateDoubleRange(value, MachineProfileLimits.MinWorkAreaMm, MachineProfileLimits.MaxWorkAreaMm, "Work Area Height", "mm");

    public static ValidationResult? ValidateMaxSValue(string? value, ValidationContext _) =>
        ValidationParsing.ValidateIntRange(value, MachineProfileLimits.MinMaxSValue, MachineProfileLimits.MaxMaxSValue, "Max Spindle S ($30)");

    public static ValidationResult? ValidateFramePowerPercent(string? value, ValidationContext _) =>
        ValidationParsing.ValidateDoubleRange(value, MachineProfileLimits.MinSafetyPowerPercent, MachineProfileLimits.MaxSafetyPowerPercent, "Frame Power (%)");

    public static ValidationResult? ValidateFrameSpeedMmPerMin(string? value, ValidationContext _) =>
        ValidationParsing.ValidateDoubleRange(value, MachineProfileLimits.MinFrameSpeedMmPerMin, MachineProfileLimits.MaxFrameSpeedMmPerMin, "Frame Speed", "mm/min");

    public static ValidationResult? ValidateFirePowerPercent(string? value, ValidationContext _) =>
        ValidationParsing.ValidateDoubleRange(value, MachineProfileLimits.MinSafetyPowerPercent, MachineProfileLimits.MaxSafetyPowerPercent, "Fire Focus Power (%)");

    public static ValidationResult? ValidateCurveToleranceMm(string? value, ValidationContext _) =>
        ValidationParsing.ValidateDoubleRange(value, MachineProfileLimits.MinCurveToleranceMm, MachineProfileLimits.MaxCurveToleranceMm, "Curve Tolerance", "mm");

    public static ValidationResult? ValidateRxBufferSizeBytes(string? value, ValidationContext _) =>
        ValidationParsing.ValidateIntRange(value, MachineProfileLimits.MinRxBufferSizeBytes, MachineProfileLimits.MaxRxBufferSizeBytes, "RX Buffer Size", "bytes");

    public static ValidationResult? ValidateStatusPollIntervalMs(string? value, ValidationContext _) =>
        ValidationParsing.ValidateIntRange(value, MachineProfileLimits.MinStatusPollIntervalMs, MachineProfileLimits.MaxStatusPollIntervalMs, "Status Poll Interval", "ms", allowZero: true);

    public static ValidationResult? ValidateCommandAckTimeoutSeconds(string? value, ValidationContext _) =>
        ValidationParsing.ValidateIntRange(value, MachineProfileLimits.MinCommandAckTimeoutSeconds, MachineProfileLimits.MaxCommandAckTimeoutSeconds, "Command ACK Timeout", "s", allowZero: true);

    public static ValidationResult? ValidateJobStartGCode(string? value, ValidationContext _) =>
        ValidateCustomGCode(value, "Job Start G-Code");

    public static ValidationResult? ValidateJobEndGCode(string? value, ValidationContext _) =>
        ValidateCustomGCode(value, "Job End G-Code");

    public static ValidationResult? ValidateJobWebhookUrl(string? value, ValidationContext context)
    {
        bool enabled = context.ObjectInstance is MachineProfileEditorViewModel vm && vm.EnableJobWebhooks;
        if (string.IsNullOrWhiteSpace(value))
        {
            return enabled
                ? new ValidationResult("Webhook URL is required when job lifecycle webhooks are enabled.")
                : ValidationResult.Success;
        }

        return MachineProfileLimits.TryValidateWebhookUrl(value, out string? error)
            ? ValidationResult.Success
            : new ValidationResult(error);
    }

    public static ValidationResult? ValidateJobWebhookTimeoutSeconds(string? value, ValidationContext _) =>
        ValidationParsing.ValidateIntRange(
            value,
            MachineProfileLimits.MinWebhookTimeoutSeconds,
            MachineProfileLimits.MaxWebhookTimeoutSeconds,
            "Webhook Timeout",
            "s");

    private static ValidationResult? ValidateCustomGCode(string? value, string fieldLabel) =>
        MachineProfileLimits.TryValidateCustomGCode(value, fieldLabel, out string? errorMessage)
            ? ValidationResult.Success
            : new ValidationResult(errorMessage);

    protected override void UpdateFieldErrorProperties()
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
        JobStartGCodeError = GetFirstError(nameof(JobStartGCode));
        JobEndGCodeError = GetFirstError(nameof(JobEndGCode));
        JobWebhookUrlError = GetFirstError(nameof(JobWebhookUrl));
        JobWebhookTimeoutError = GetFirstError(nameof(JobWebhookTimeoutSecondsText));
    }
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
        string profileName = string.IsNullOrWhiteSpace(SelectedProfile.Name) ? "this machine profile" : SelectedProfile.Name;
        if (!_dialogs.ConfirmWarning(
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
        string? path = _dialogs.OpenFile("JSON Files (*.json)|*.json");
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            var list = JsonStore.ImportMachineProfiles(path);
            var nonDefaultProfiles = list
                .Where(p => p is not null && MachineProfileLimits.HasNonDefaultCustomGCode(p))
                .Select(p => new ImportedProfileCustomGCode(p.Name, p.JobStartGCode, p.JobEndGCode))
                .ToList();

            if (nonDefaultProfiles.Count > 0)
            {
                var choice = _dialogs.ConfirmImportedCustomGCode(nonDefaultProfiles);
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
