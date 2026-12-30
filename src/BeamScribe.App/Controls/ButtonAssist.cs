using System.Windows;

namespace BeamScribe.App.Controls;

public static class ButtonAssist
{
    public static readonly DependencyProperty IsSuccessActiveProperty =
        DependencyProperty.RegisterAttached(
            "IsSuccessActive",
            typeof(bool),
            typeof(ButtonAssist),
            new PropertyMetadata(false));

    public static bool GetIsSuccessActive(DependencyObject obj) =>
        (bool)obj.GetValue(IsSuccessActiveProperty);

    public static void SetIsSuccessActive(DependencyObject obj, bool value) =>
        obj.SetValue(IsSuccessActiveProperty, value);
}
