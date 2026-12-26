using System.ComponentModel.DataAnnotations;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BeamScribe.App.ViewModels;

public partial class GridArrayDialogViewModel : ValidatedViewModelBase
{
    private static readonly string[] FieldOrder =
    [
        nameof(ColumnsText),
        nameof(RowsText),
        nameof(XGapText),
        nameof(YGapText)
    ];

    [ObservableProperty]
    [CustomValidation(typeof(GridArrayDialogViewModel), nameof(ValidateColumns))]
    public partial string ColumnsText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(GridArrayDialogViewModel), nameof(ValidateRows))]
    public partial string RowsText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(GridArrayDialogViewModel), nameof(ValidateXGap))]
    public partial string XGapText { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(GridArrayDialogViewModel), nameof(ValidateYGap))]
    public partial string YGapText { get; set; }

    [ObservableProperty] public partial string ColumnsError { get; set; }
    [ObservableProperty] public partial string RowsError { get; set; }
    [ObservableProperty] public partial string XGapError { get; set; }
    [ObservableProperty] public partial string YGapError { get; set; }

    public int Columns { get; private set; } = 3;
    public int Rows { get; private set; } = 2;
    public double XGapMm { get; private set; } = 5.0;
    public double YGapMm { get; private set; } = 5.0;

    protected override IReadOnlyList<string> ValidationFieldOrder => FieldOrder;

    public GridArrayDialogViewModel()
    {
        ColumnsText = "3";
        RowsText = "2";
        XGapText = "5.0";
        YGapText = "5.0";
        ColumnsError = string.Empty;
        RowsError = string.Empty;
        XGapError = string.Empty;
        YGapError = string.Empty;
    }

    partial void OnColumnsTextChanged(string value) => RevalidateIfInvalid(value, nameof(ColumnsText));
    partial void OnRowsTextChanged(string value) => RevalidateIfInvalid(value, nameof(RowsText));
    partial void OnXGapTextChanged(string value) => RevalidateIfInvalid(value, nameof(XGapText));
    partial void OnYGapTextChanged(string value) => RevalidateIfInvalid(value, nameof(YGapText));

    public void ValidateField(string propertyName)
    {
        switch (propertyName)
        {
            case nameof(ColumnsText): ValidateProperty(ColumnsText, nameof(ColumnsText)); break;
            case nameof(RowsText): ValidateProperty(RowsText, nameof(RowsText)); break;
            case nameof(XGapText): ValidateProperty(XGapText, nameof(XGapText)); break;
            case nameof(YGapText): ValidateProperty(YGapText, nameof(YGapText)); break;
        }
    }

    public bool TrySubmit()
    {
        if (!ValidateAll())
        {
            return false;
        }

        if (!ValidationParsing.TryParseInt(ColumnsText, out int cols) ||
            !ValidationParsing.TryParseInt(RowsText, out int rows) ||
            !ValidationParsing.TryParseFiniteDouble(XGapText, out double xGap) ||
            !ValidationParsing.TryParseFiniteDouble(YGapText, out double yGap))
        {
            return false;
        }

        Columns = cols;
        Rows = rows;
        XGapMm = xGap;
        YGapMm = yGap;
        return true;
    }

    public static ValidationResult? ValidateColumns(string? value, ValidationContext _) =>
        ValidationParsing.ValidateIntRange(value, 1, 100, "Columns (X)");

    public static ValidationResult? ValidateRows(string? value, ValidationContext _) =>
        ValidationParsing.ValidateIntRange(value, 1, 100, "Rows (Y)");

    public static ValidationResult? ValidateXGap(string? value, ValidationContext context) =>
        ValidationParsing.TryParseFiniteDouble(value, out _)
            ? ValidationResult.Success
            : new ValidationResult("X Gap (mm) must be a valid number.");

    public static ValidationResult? ValidateYGap(string? value, ValidationContext context) =>
        ValidationParsing.TryParseFiniteDouble(value, out _)
            ? ValidationResult.Success
            : new ValidationResult("Y Gap (mm) must be a valid number.");

    protected override void UpdateFieldErrorProperties()
    {
        ColumnsError = GetFirstError(nameof(ColumnsText));
        RowsError = GetFirstError(nameof(RowsText));
        XGapError = GetFirstError(nameof(XGapText));
        YGapError = GetFirstError(nameof(YGapText));
    }
}
