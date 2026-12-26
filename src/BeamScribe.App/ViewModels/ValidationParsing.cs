using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace BeamScribe.App.ViewModels;

internal static class ValidationParsing
{
    public static bool TryParseFiniteDouble(string? raw, out double value)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            value = 0;
            return false;
        }

        string trimmed = raw.Trim();
        if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value))
        {
            return true;
        }

        if (double.TryParse(trimmed.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    public static bool TryParseInt(string? raw, out int value)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            value = 0;
            return false;
        }

        return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    public static double ParseDoubleOrDefault(string? raw, double fallback) =>
        TryParseFiniteDouble(raw, out double value) ? value : fallback;

    public static int ParseIntOrDefault(string? raw, int fallback) =>
        TryParseInt(raw, out int value) ? value : fallback;

    public static ValidationResult? ValidateDoubleRange(
        string? value,
        double min,
        double max,
        string fieldLabel,
        string? unit = null)
    {
        if (TryParseFiniteDouble(value, out double parsed) && parsed >= min && parsed <= max)
        {
            return ValidationResult.Success;
        }

        string suffix = string.IsNullOrEmpty(unit) ? string.Empty : $" {unit}";
        return new ValidationResult(
            $"{fieldLabel} must be a number between {min.ToString(CultureInfo.InvariantCulture)} and {max.ToString(CultureInfo.InvariantCulture)}{suffix}.");
    }

    public static ValidationResult? ValidateIntRange(
        string? value,
        int min,
        int max,
        string fieldLabel,
        string? unit = null,
        bool allowZero = false)
    {
        if (TryParseInt(value, out int parsed) &&
            ((allowZero && parsed == 0) || (parsed >= min && parsed <= max)))
        {
            return ValidationResult.Success;
        }

        string suffix = string.IsNullOrEmpty(unit) ? string.Empty : $" {unit}";
        string prefix = allowZero ? "0 (disabled) or an integer" : "an integer";
        return new ValidationResult(
            $"{fieldLabel} must be {prefix} between {min.ToString(CultureInfo.InvariantCulture)} and {max.ToString(CultureInfo.InvariantCulture)}{suffix}.");
    }
}
