using System.ComponentModel.DataAnnotations;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BeamScribe.App.ViewModels;

public partial class TextDialogViewModel : ObservableValidator
{
    private static readonly string[] FieldOrder =
    [
        nameof(Text),
        nameof(FontSizeText)
    ];

    [ObservableProperty]
    [CustomValidation(typeof(TextDialogViewModel), nameof(ValidateText))]
    public partial string Text { get; set; }

    [ObservableProperty] public partial string SelectedFontFamily { get; set; }

    [ObservableProperty]
    [CustomValidation(typeof(TextDialogViewModel), nameof(ValidateFontSize))]
    public partial string FontSizeText { get; set; }

    [ObservableProperty] public partial bool IsBold { get; set; }
    [ObservableProperty] public partial bool IsItalic { get; set; }

    [ObservableProperty] public partial string TextError { get; set; }
    [ObservableProperty] public partial string FontSizeError { get; set; }
    [ObservableProperty] public partial string ValidationSummary { get; set; }

    public string ResultText { get; private set; } = "BeamScribe";
    public double ResultFontSizeMm { get; private set; } = 20;

    public bool HasValidationErrors => HasErrors;

    public string? FirstInvalidPropertyName =>
        FieldOrder.FirstOrDefault(prop => GetErrors(prop).Any());

    public TextDialogViewModel()
    {
        Text = "BeamScribe";
        SelectedFontFamily = "Arial";
        FontSizeText = "20";
        TextError = string.Empty;
        FontSizeError = string.Empty;
        ValidationSummary = string.Empty;

        ErrorsChanged += (_, _) => UpdateErrorProperties();
    }

    partial void OnTextChanged(string value) => RevalidateIfInvalid(value, nameof(Text));
    partial void OnFontSizeTextChanged(string value) => RevalidateIfInvalid(value, nameof(FontSizeText));

    public void ValidateField(string propertyName)
    {
        switch (propertyName)
        {
            case nameof(Text): ValidateProperty(Text, nameof(Text)); break;
            case nameof(FontSizeText): ValidateProperty(FontSizeText, nameof(FontSizeText)); break;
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

        string trimmed = Text.Trim();
        if (string.IsNullOrEmpty(trimmed) ||
            !ValidationParsing.TryParseFiniteDouble(FontSizeText, out double size) ||
            size <= 0.5)
        {
            return false;
        }

        ResultText = trimmed;
        ResultFontSizeMm = size;
        return true;
    }

    public static ValidationResult? ValidateText(string? value, ValidationContext _) =>
        !string.IsNullOrWhiteSpace(value)
            ? ValidationResult.Success
            : new ValidationResult("Text is required. Enter text to add.");

    public static ValidationResult? ValidateFontSize(string? value, ValidationContext _) =>
        ValidationParsing.TryParseFiniteDouble(value, out double size) && size > 0.5
            ? ValidationResult.Success
            : new ValidationResult("Height (mm) must be a number greater than 0.5 mm.");

    private void RevalidateIfInvalid(string value, string propertyName)
    {
        if (GetErrors(propertyName).Any())
        {
            ValidateProperty(value, propertyName);
        }
    }

    private void UpdateErrorProperties()
    {
        TextError = GetFirstError(nameof(Text));
        FontSizeError = GetFirstError(nameof(FontSizeText));

        var messages = new[] { TextError, FontSizeError }
            .Where(m => !string.IsNullOrEmpty(m));
        ValidationSummary = string.Join(" ", messages);
        OnPropertyChanged(nameof(HasValidationErrors));
        OnPropertyChanged(nameof(FirstInvalidPropertyName));
    }

    private string GetFirstError(string propertyName) =>
        GetErrors(propertyName).FirstOrDefault()?.ErrorMessage ?? string.Empty;
}
