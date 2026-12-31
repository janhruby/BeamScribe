using System.ComponentModel.DataAnnotations;
using System.Globalization;
using BeamScribe.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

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
    [CustomValidation(typeof(MachineProfileValidationRules), nameof(MachineProfileValidationRules.ValidateName))]
    public partial string Name { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileValidationRules), nameof(MachineProfileValidationRules.ValidateWorkAreaWidth))]
    public partial string WorkAreaWidthText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileValidationRules), nameof(MachineProfileValidationRules.ValidateWorkAreaHeight))]
    public partial string WorkAreaHeightText { get; set; }

    [ObservableProperty] public partial int BaudRate { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileValidationRules), nameof(MachineProfileValidationRules.ValidateMaxSValue))]
    public partial string MaxSValueText { get; set; }

    [ObservableProperty] public partial LaserCommandMode LaserCommandMode { get; set; }
    [ObservableProperty] public partial OriginMode DefaultOriginMode { get; set; }
    [ObservableProperty] public partial bool HasHoming { get; set; }
    [ObservableProperty] public partial bool HomeBeforeStart { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileValidationRules), nameof(MachineProfileValidationRules.ValidateFramePowerPercent))]
    public partial string FramePowerPercentText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileValidationRules), nameof(MachineProfileValidationRules.ValidateFrameSpeedMmPerMin))]
    public partial string FrameSpeedMmPerMinText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileValidationRules), nameof(MachineProfileValidationRules.ValidateFirePowerPercent))]
    public partial string FirePowerPercentText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileValidationRules), nameof(MachineProfileValidationRules.ValidateCurveToleranceMm))]
    public partial string CurveToleranceMmText { get; set; }

    [ObservableProperty] public partial bool AutoConnectOnStartup { get; set; }
    [ObservableProperty] public partial GrblStreamingMode StreamingMode { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileValidationRules), nameof(MachineProfileValidationRules.ValidateRxBufferSizeBytes))]
    public partial string RxBufferSizeBytesText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileValidationRules), nameof(MachineProfileValidationRules.ValidateStatusPollIntervalMs))]
    public partial string StatusPollIntervalMsText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileValidationRules), nameof(MachineProfileValidationRules.ValidateCommandAckTimeoutSeconds))]
    public partial string CommandAckTimeoutSecondsText { get; set; }

    [ObservableProperty] public partial bool PollStatusDuringJob { get; set; }
    [ObservableProperty] public partial bool DtrEnable { get; set; }
    [ObservableProperty] public partial bool RtsEnable { get; set; }
    [ObservableProperty] public partial bool UseCrLfLineEndings { get; set; }
    [ObservableProperty] public partial bool UseCompactGCode { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileValidationRules), nameof(MachineProfileValidationRules.ValidateJobStartGCode))]
    public partial string JobStartGCode { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileValidationRules), nameof(MachineProfileValidationRules.ValidateJobEndGCode))]
    public partial string JobEndGCode { get; set; }

    [ObservableProperty] public partial bool EnableJobWebhooks { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileValidationRules), nameof(MachineProfileValidationRules.ValidateJobWebhookUrl))]
    public partial string JobWebhookUrl { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(MachineProfileValidationRules), nameof(MachineProfileValidationRules.ValidateJobWebhookTimeoutSeconds))]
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
