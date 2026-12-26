using System.Windows;

namespace BeamScribe.App.Controls;

public static class InputAssist
{
    public static readonly DependencyProperty UnitSuffixProperty =
        DependencyProperty.RegisterAttached(
            "UnitSuffix",
            typeof(string),
            typeof(InputAssist),
            new FrameworkPropertyMetadata(string.Empty));

    public static readonly DependencyProperty PlaceholderTextProperty =
        DependencyProperty.RegisterAttached(
            "PlaceholderText",
            typeof(string),
            typeof(InputAssist),
            new FrameworkPropertyMetadata(string.Empty));

    public static readonly DependencyProperty HelperTextProperty =
        DependencyProperty.RegisterAttached(
            "HelperText",
            typeof(string),
            typeof(InputAssist),
            new FrameworkPropertyMetadata(string.Empty));

    public static string? GetUnitSuffix(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (string?)element.GetValue(UnitSuffixProperty);
    }

    public static void SetUnitSuffix(DependencyObject element, string? value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(UnitSuffixProperty, value ?? string.Empty);
    }

    public static string? GetPlaceholderText(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (string?)element.GetValue(PlaceholderTextProperty);
    }

    public static void SetPlaceholderText(DependencyObject element, string? value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(PlaceholderTextProperty, value ?? string.Empty);
    }

    public static string? GetHelperText(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (string?)element.GetValue(HelperTextProperty);
    }

    public static void SetHelperText(DependencyObject element, string? value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(HelperTextProperty, value ?? string.Empty);
    }
}
