using System.ComponentModel.DataAnnotations;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BeamScribe.App.ViewModels;

public partial class OffsetDialogViewModel : ValidatedViewModelBase
{
    private static readonly string[] FieldOrder =
    [
        nameof(OffsetText)
    ];

    [ObservableProperty]
    [CustomValidation(typeof(OffsetDialogViewModel), nameof(ValidateOffset))]
    public partial string OffsetText { get; set; }

    [ObservableProperty]
    public partial OffsetCornerStyle SelectedCornerStyle { get; set; }

    [ObservableProperty]
    public partial string OffsetError { get; set; }

    public Array CornerStyles => Enum.GetValues<OffsetCornerStyle>();

    public double OffsetMm { get; private set; } = 2.0;

    protected override IReadOnlyList<string> ValidationFieldOrder => FieldOrder;

    public OffsetDialogViewModel()
    {
        OffsetText = "2.0";
        SelectedCornerStyle = OffsetCornerStyle.Round;
        OffsetError = string.Empty;
    }

    partial void OnOffsetTextChanged(string value) => RevalidateIfInvalid(value, nameof(OffsetText));

    public void ValidateField(string propertyName)
    {
        if (propertyName == nameof(OffsetText))
        {
            ValidateProperty(OffsetText, nameof(OffsetText));
        }
    }

    public bool TrySubmit()
    {
        if (!ValidateAll())
        {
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

        if (Math.Abs(offset) > ShapeGeometryOperations.MaxOffsetMm)
        {
            return new ValidationResult($"Offset distance must be between -{ShapeGeometryOperations.MaxOffsetMm:0} and {ShapeGeometryOperations.MaxOffsetMm:0} mm.");
        }

        return ValidationResult.Success;
    }

    protected override void UpdateFieldErrorProperties()
    {
        OffsetError = GetFirstError(nameof(OffsetText));
    }
}
