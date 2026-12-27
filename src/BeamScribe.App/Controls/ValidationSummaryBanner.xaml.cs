using System.Windows;
using System.Windows.Controls;
using BeamScribe.App.Services;

namespace BeamScribe.App.Controls;

public partial class ValidationSummaryBanner : UserControl
{
    public const string DefaultSummaryName = "Validation error summary";

    public static readonly DependencyProperty SummaryNameProperty =
        DependencyProperty.Register(
            nameof(SummaryName),
            typeof(string),
            typeof(ValidationSummaryBanner),
            new PropertyMetadata(DefaultSummaryName));

    public string SummaryName
    {
        get => (string)GetValue(SummaryNameProperty);
        set => SetValue(SummaryNameProperty, value);
    }

    public ValidationSummaryBanner()
    {
        InitializeComponent();
    }

    public void Announce() => LiveRegionHelper.Announce(ErrorSummaryText);
}
