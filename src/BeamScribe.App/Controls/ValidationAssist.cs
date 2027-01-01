using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using BeamScribe.App.ViewModels;

namespace BeamScribe.App.Controls;

public static class ValidationAssist
{
    public static readonly DependencyProperty FieldNameProperty =
        DependencyProperty.RegisterAttached(
            "FieldName",
            typeof(string),
            typeof(ValidationAssist),
            new PropertyMetadata(string.Empty, OnFieldNameChanged));

    public static string? GetFieldName(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (string?)element.GetValue(FieldNameProperty);
    }

    public static void SetFieldName(DependencyObject element, string? value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(FieldNameProperty, value ?? string.Empty);
    }

    public static void AnnounceAndFocusFirstInvalid(
        DependencyObject root,
        ValidationSummaryBanner banner,
        ValidatedViewModelBase? viewModel)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(banner);

        banner.Announce();

        string? fieldName = viewModel?.FirstInvalidPropertyName;
        if (string.IsNullOrEmpty(fieldName))
        {
            return;
        }

        FrameworkElement? target = FindElementByFieldName(root, fieldName);
        if (target is null)
        {
            return;
        }

        target.BringIntoView();
        target.Focus();
        if (target is TextBoxBase textBox)
        {
            textBox.SelectAll();
        }
    }

    private static void OnFieldNameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        string? oldValue = e.OldValue as string;
        string? newValue = e.NewValue as string;

        if (!string.IsNullOrWhiteSpace(oldValue))
        {
            element.LostFocus -= OnElementLostFocus;
        }

        if (!string.IsNullOrWhiteSpace(newValue))
        {
            element.LostFocus += OnElementLostFocus;
        }
    }

    private static void OnElementLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element)
        {
            return;
        }

        string? fieldName = GetFieldName(element);
        if (string.IsNullOrWhiteSpace(fieldName))
        {
            return;
        }

        if (element.DataContext is ValidatedViewModelBase viewModel)
        {
            viewModel.ValidateField(fieldName);
        }
    }

    private static FrameworkElement? FindElementByFieldName(DependencyObject root, string fieldName)
    {
        var visited = new HashSet<DependencyObject>();
        return FindElementByFieldNameCore(root, fieldName, visited);
    }

    private static FrameworkElement? FindElementByFieldNameCore(
        DependencyObject current,
        string fieldName,
        HashSet<DependencyObject> visited)
    {
        if (!visited.Add(current))
        {
            return null;
        }

        if (current is FrameworkElement element &&
            string.Equals(GetFieldName(element), fieldName, StringComparison.Ordinal))
        {
            return element;
        }

        if (current is Visual or Visual3D)
        {
            int count = VisualTreeHelper.GetChildrenCount(current);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(current, i);
                FrameworkElement? match = FindElementByFieldNameCore(child, fieldName, visited);
                if (match is not null)
                {
                    return match;
                }
            }
        }

        foreach (object? logicalChild in LogicalTreeHelper.GetChildren(current))
        {
            if (logicalChild is DependencyObject childDepObj)
            {
                FrameworkElement? match = FindElementByFieldNameCore(childDepObj, fieldName, visited);
                if (match is not null)
                {
                    return match;
                }
            }
        }

        return null;
    }
}
