using System.ComponentModel.DataAnnotations;
using BeamScribe.Core.Models;

namespace BeamScribe.App.ViewModels;

internal static class MachineProfileValidationRules
{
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
}
