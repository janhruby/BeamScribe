using System.ComponentModel.DataAnnotations;

namespace BeamScribe.App.ViewModels;

internal static class TransformBarValidationRules
{
    public static ValidationResult? ValidateX(string? value, ValidationContext context) =>
        ValidationParsing.TryParseFiniteDouble(value, out _)
            ? ValidationResult.Success
            : new ValidationResult("X must be a valid number (mm).");

    public static ValidationResult? ValidateY(string? value, ValidationContext context) =>
        ValidationParsing.TryParseFiniteDouble(value, out _)
            ? ValidationResult.Success
            : new ValidationResult("Y must be a valid number (mm).");

    public static ValidationResult? ValidateW(string? value, ValidationContext context) =>
        ValidationParsing.TryParseFiniteDouble(value, out double w) && w >= 0.1
            ? ValidationResult.Success
            : new ValidationResult("W must be a number of at least 0.1 mm.");

    public static ValidationResult? ValidateH(string? value, ValidationContext context) =>
        ValidationParsing.TryParseFiniteDouble(value, out double h) && h >= 0.1
            ? ValidationResult.Success
            : new ValidationResult("H must be a number of at least 0.1 mm.");

    public static ValidationResult? ValidateRot(string? value, ValidationContext context) =>
        ValidationParsing.TryParseFiniteDouble(value, out _)
            ? ValidationResult.Success
            : new ValidationResult("Rot must be a valid angle in degrees.");

    public static ValidationResult? ValidateCornerRadius(string? value, ValidationContext context) =>
        ValidationParsing.TryParseFiniteDouble(value, out double r) && r >= 0
            ? ValidationResult.Success
            : new ValidationResult("R (corner radius) must be a number of at least 0 mm.");
}
