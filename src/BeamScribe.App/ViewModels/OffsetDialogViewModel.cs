using System.ComponentModel.DataAnnotations;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BeamScribe.App.ViewModels;

public partial class OffsetDialogViewModel : ObservableValidator
{
    [ObservableProperty]
    [CustomValidation(typeof(OffsetDialogViewModel), nameof(ValidateOffset))]
    public partial string OffsetText { get; set; }

    [ObservableProperty]
    public partial OffsetCornerStyle SelectedCornerStyle { get; set; }

    [ObservableProperty]
    public partial string OffsetError { get; set; }

    [ObservableProperty]
    public partial string ValidationSummary { get; set; }

    public Array CornerStyles => Enum.GetValues<OffsetCornerStyle>();

    public double OffsetMm { get; private set; } = 2.0;

    public bool HasValidationErrors => HasErrors;

    public string? FirstInvalidPropertyName =>
        GetErrors(nameof(OffsetText)).Any() ? nameof(OffsetText) : null;

    public OffsetDialogViewModel()
    {
        OffsetText = "2.0";
        SelectedCornerStyle = OffsetCornerStyle.Round;
        OffsetError = string.Empty;
        ValidationSummary = string.Empty;

        ErrorsChanged += (_, _) => UpdateErrorProperties();
    }

    partial void OnOffsetTextChanged(string value)
    {
        if (GetErrors(nameof(OffsetText)).Any())
        {
            ValidateProperty(value, nameof(OffsetText));
        }
    }

    public void ValidateField(string propertyName)
    {
        if (propertyName == nameof(OffsetText))
        {
            ValidateProperty(OffsetText, nameof(OffsetText));
        }
    }

    public bool TrySubmit()
    {
        ValidateAllProperties();
        if (HasErrors)
        {
            UpdateErrorProperties();
            return false;
        }

        if (!ValidationParsing.TryParseFiniteDouble(OffsetText, out double offset))
        {
            return false;
        }

        OffsetMm = offset;
        return true;
    }

    public static ValidationResult? ValidateOffset(string? value, ValidationContext _)
    {
        if (!ValidationParsing.TryParseFiniteDouble(value, out double offset))
        {
            return new ValidationResult("Offset distance must be a valid number.");
        }

        if (Math.Abs(offset) < 1e-4)
        {
            return new ValidationResult("Offset distance cannot be 0. Use a positive value to inflate or a negative value to deflate.");
        }

        if (Math.Abs(offset) > DocumentEditor.MaxOffsetMm)
        {
            return new ValidationResult($"Offset distance must be between -{DocumentEditor.MaxOffsetMm:0} and {DocumentEditor.MaxOffsetMm:0} mm.");
        }

        return ValidationResult.Success;
    }

    private void UpdateErrorProperties()
    {
        OffsetError = GetErrors(nameof(OffsetText)).FirstOrDefault()?.ErrorMessage ?? string.Empty;
        ValidationSummary = OffsetError;
        OnPropertyChanged(nameof(HasValidationErrors));
        OnPropertyChanged(nameof(FirstInvalidPropertyName));
    }
}
