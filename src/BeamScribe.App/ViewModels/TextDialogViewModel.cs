using System.ComponentModel.DataAnnotations;
using BeamScribe.Core.Toolpath;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BeamScribe.App.ViewModels;

public partial class TextDialogViewModel : ValidatedViewModelBase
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

    public string ResultText { get; private set; } = "BeamScribe";
    public double ResultFontSizeMm { get; private set; } = 20;

    protected override IReadOnlyList<string> ValidationFieldOrder => FieldOrder;

    public TextDialogViewModel()
    {
        Text = "BeamScribe";
        SelectedFontFamily = "Arial";
        FontSizeText = "20";
        TextError = string.Empty;
        FontSizeError = string.Empty;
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
        if (!ValidateAll())
        {
            return false;
        }

        string trimmed = Text.Trim();
        if (string.IsNullOrEmpty(trimmed) ||
            trimmed.Length > ToolpathLimits.DefaultMaxTextLength ||
            !ValidationParsing.TryParseFiniteDouble(FontSizeText, out double size) ||
            size < ToolpathLimits.MinFontSizeMm ||
            size > ToolpathLimits.DefaultMaxFontSizeMm)
        {
            return false;
        }

        ResultText = trimmed;
        ResultFontSizeMm = size;
        return true;
    }

    public static ValidationResult? ValidateText(string? value, ValidationContext _)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return new ValidationResult("Text is required. Enter text to add.");
        }

        if (value.Trim().Length > ToolpathLimits.DefaultMaxTextLength)
        {
            return new ValidationResult($"Text must be at most {ToolpathLimits.DefaultMaxTextLength:N0} characters.");
        }

        return ValidationResult.Success;
    }

    public static ValidationResult? ValidateFontSize(string? value, ValidationContext _) =>
        ValidationParsing.TryParseFiniteDouble(value, out double size) &&
        size >= ToolpathLimits.MinFontSizeMm &&
        size <= ToolpathLimits.DefaultMaxFontSizeMm
            ? ValidationResult.Success
            : new ValidationResult($"Height (mm) must be a number between {ToolpathLimits.MinFontSizeMm:0.##} and {ToolpathLimits.DefaultMaxFontSizeMm:N0} mm.");

    protected override void UpdateFieldErrorProperties()
    {
        TextError = GetFirstError(nameof(Text));
        FontSizeError = GetFirstError(nameof(FontSizeText));
    }
}
