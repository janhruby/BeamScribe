using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace BeamScribe.App.Tests;

public class DarkThemeInputHintsTests
{
    private static readonly XNamespace WpfNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace ControlsNs = "clr-namespace:BeamScribe.App.Controls";

    [Fact]
    public void TextMutedColor_MeetsWcagAaTextContrastOnDarkSurfaces()
    {
        var doc = XamlTestHelper.LoadMergedDarkTheme();
        var colors = doc.Root!.Elements(WpfNs + "Color")
            .ToDictionary(e => e.Attribute(XamlNs + "Key")!.Value, e => e.Value.Trim());

        string mutedText = colors["TextMutedColor"];
        Assert.Equal("#A6A6A6", mutedText, StringComparer.OrdinalIgnoreCase);
        Assert.True(ComputeContrastRatio(mutedText, colors["BgWindowColor"]) >= 4.5);
        Assert.True(ComputeContrastRatio(mutedText, colors["BgPanelColor"]) >= 4.5);
        Assert.True(ComputeContrastRatio(mutedText, colors["BgControlColor"]) >= 4.5);
    }

    [Fact]
    public void DarkTheme_DefinesFormFieldLabelStyleAndFormHintTextStyle()
    {
        var doc = XamlTestHelper.LoadMergedDarkTheme();
        var root = doc.Root!;

        var labelStyle = FindStyleByKey(root, "FormFieldLabelStyle");
        Assert.Equal("Label", labelStyle.Attribute("TargetType")?.Value);
        Assert.Equal("{StaticResource TextMutedBrush}", GetSetterValue(labelStyle, "Foreground"));
        Assert.Equal("0", GetSetterValue(labelStyle, "Padding"));

        var hintStyle = FindStyleByKey(root, "FormHintTextStyle");
        Assert.Equal("TextBlock", hintStyle.Attribute("TargetType")?.Value);
        Assert.Equal("{StaticResource TextMutedBrush}", GetSetterValue(hintStyle, "Foreground"));
        Assert.Equal("11", GetSetterValue(hintStyle, "FontSize"));
        Assert.Equal("Wrap", GetSetterValue(hintStyle, "TextWrapping"));
    }

    [Fact]
    public void CompactTextBoxStyle_SupportsPlaceholderUnitSuffixAndHelperText()
    {
        var doc = XamlTestHelper.LoadMergedDarkTheme();
        var style = FindStyleByKey(doc.Root!, "CompactTextBoxStyle");

        string? helpTextSetter = GetSetterValue(style, "AutomationProperties.HelpText");
        Assert.NotNull(helpTextSetter);
        Assert.Contains("InputAssist.HelperText", helpTextSetter, StringComparison.Ordinal);

        var template = style.Descendants(WpfNs + "ControlTemplate").Single();
        Assert.Contains(template.Descendants(WpfNs + "ScrollViewer"), sv => sv.Attribute(XamlNs + "Name")?.Value == "PART_ContentHost");

        var placeholder = template.Descendants(WpfNs + "TextBlock")
            .Single(tb => tb.Attribute(XamlNs + "Name")?.Value == "PlaceholderTextBlock");
        Assert.Equal("False", placeholder.Attribute("IsHitTestVisible")?.Value);
        Assert.Equal("{StaticResource TextMutedBrush}", placeholder.Attribute("Foreground")?.Value);
        Assert.Contains("InputAssist.PlaceholderText", placeholder.Attribute("Text")?.Value ?? string.Empty, StringComparison.Ordinal);

        var unitSuffix = template.Descendants(WpfNs + "TextBlock")
            .Single(tb => tb.Attribute(XamlNs + "Name")?.Value == "UnitSuffixTextBlock");
        Assert.Equal("False", unitSuffix.Attribute("IsHitTestVisible")?.Value);
        Assert.Equal("{StaticResource TextMutedBrush}", unitSuffix.Attribute("Foreground")?.Value);
        Assert.Contains("InputAssist.UnitSuffix", unitSuffix.Attribute("Text")?.Value ?? string.Empty, StringComparison.Ordinal);

        var triggers = template.Descendants(WpfNs + "ControlTemplate.Triggers")
            .Elements(WpfNs + "Trigger")
            .ToList();

        Assert.Contains(triggers, t => t.Attribute("Property")?.Value == "Text" && t.Attribute("Value")?.Value == string.Empty);
        Assert.Contains(triggers, t => t.Attribute("Property")?.Value == "controls:InputAssist.PlaceholderText" && t.Attribute("Value")?.Value == string.Empty);
        Assert.Contains(triggers, t => t.Attribute("Property")?.Value == "controls:InputAssist.UnitSuffix" && t.Attribute("Value")?.Value == string.Empty);
    }

    [Theory]
    [InlineData("src/BeamScribe.App/Views/Shell/TransformToolbarControl.xaml", "NumCornerBox", "Radius:")]
    [InlineData("src/BeamScribe.App/Views/Shell/TransformToolbarControl.xaml", "GridSpacingBox", "Grid:")]
    [InlineData("src/BeamScribe.App/Views/Shell/LayersPanelControl.xaml", "LayerColorComboBox", "Color:")]
    [InlineData("src/BeamScribe.App/Views/Shell/LayersPanelControl.xaml", "LayerNameTextBox", "Name:")]
    [InlineData("src/BeamScribe.App/Views/Shell/MachinePanelControl.xaml", "SerialPortComboBox", "Port:")]
    [InlineData("src/BeamScribe.App/Views/Shell/MachinePanelControl.xaml", "ConsoleInputBox", "Command:")]
    [InlineData("src/BeamScribe.App/Views/PresetsDialog.xaml", "PresetSearchBox", "Search presets:")]
    [InlineData("src/BeamScribe.App/Views/GCodePreviewWindow.xaml", "ScrubMoveSlider", "Move:")]
    public void PreviouslyUnlabeledInputs_HaveVisibleTargetedLabels(
        string relativePath,
        string targetElementName,
        string expectedLabelContent)
    {
        var doc = LoadXaml(relativePath.Split('/'));

        var targetElement = doc.Descendants()
            .SingleOrDefault(e => e.Attribute(XamlNs + "Name")?.Value == targetElementName);
        Assert.NotNull(targetElement);

        var label = doc.Descendants(WpfNs + "Label")
            .SingleOrDefault(l => l.Attribute("Target")?.Value == $"{{Binding ElementName={targetElementName}}}");
        Assert.NotNull(label);
        Assert.Equal(expectedLabelContent, label!.Attribute("Content")?.Value);
        Assert.Equal("{StaticResource FormFieldLabelStyle}", label.Attribute("Style")?.Value);
    }

    [Theory]
    [InlineData("src/BeamScribe.App/Views/Shell/LayersPanelControl.xaml", "LayerNameTextBox")]
    [InlineData("src/BeamScribe.App/Views/Shell/MachinePanelControl.xaml", "ConsoleInputBox")]
    [InlineData("src/BeamScribe.App/Views/PresetsDialog.xaml", "PresetSearchBox")]
    public void FreeTextInputs_ProvideSupplementaryPlaceholders(string relativePath, string elementName)
    {
        var doc = LoadXaml(relativePath.Split('/'));
        var input = doc.Descendants(WpfNs + "TextBox")
            .Single(tb => tb.Attribute(XamlNs + "Name")?.Value == elementName);

        string? placeholder = input.Attribute(ControlsNs + "InputAssist.PlaceholderText")?.Value;
        Assert.False(string.IsNullOrWhiteSpace(placeholder));
    }

    [Theory]
    [InlineData("NumCornerBox", "mm")]
    [InlineData("GridSpacingBox", "mm")]
    [InlineData("LayerSpeedBox", "mm/min")]
    [InlineData("LayerPowerBox", "%")]
    [InlineData("LayerHatchIntervalBox", "mm")]
    [InlineData("LayerHatchAngleBox", "°")]
    [InlineData("LayerOverscanBox", "mm")]
    [InlineData("LayerKerfOffsetBox", "mm")]
    [InlineData("LayerDashLengthBox", "mm")]
    [InlineData("LayerDashGapBox", "mm")]
    public void MainWindowNumericInputs_ExposeVisibleUnitSuffixAndRetainToolTip(
        string elementName,
        string expectedUnit)
    {
        var doc = XamlTestHelper.LoadShellAndMainWindowXaml();
        var input = doc.Descendants(WpfNs + "TextBox")
            .Single(tb => tb.Attribute(XamlNs + "Name")?.Value == elementName);

        Assert.Equal(expectedUnit, input.Attribute(ControlsNs + "InputAssist.UnitSuffix")?.Value);
        Assert.False(string.IsNullOrWhiteSpace(input.Attribute("ToolTip")?.Value));
    }

    [Theory]
    [InlineData("src/BeamScribe.App/Views/Shell/LayersPanelControl.xaml", "LayerPowerBox", "0-100%")]
    [InlineData("src/BeamScribe.App/Views/Shell/LayersPanelControl.xaml", "LayerKerfOffsetBox", "+ outward, - inward")]
    [InlineData("src/BeamScribe.App/Views/Shell/LayersPanelControl.xaml", "LayerDashGapBox", "0 = solid")]
    [InlineData("src/BeamScribe.App/Views/PresetsDialog.xaml", "KerfOffsetInput", "+ outward, - inward")]
    [InlineData("src/BeamScribe.App/Views/MachineSettingsDialog.xaml", "RxBufferSizeInput", "Range: 32-127 bytes (64 safest)")]
    [InlineData("src/BeamScribe.App/Views/MachineSettingsDialog.xaml", "StatusPollIntervalInput", "Range: 100-5000 ms (0 disables)")]
    [InlineData("src/BeamScribe.App/Views/MachineSettingsDialog.xaml", "CommandAckTimeoutInput", "Range: 5-600 s (0 disables)")]
    public void ConstrainedParameterInputs_ExposeVisibleHintCaptionAndHelperText(
        string relativePath,
        string elementName,
        string expectedHint)
    {
        var doc = LoadXaml(relativePath.Split('/'));
        var input = doc.Descendants(WpfNs + "TextBox")
            .Single(tb => tb.Attribute(XamlNs + "Name")?.Value == elementName);

        Assert.False(string.IsNullOrWhiteSpace(input.Attribute("ToolTip")?.Value));
        Assert.False(string.IsNullOrWhiteSpace(input.Attribute(ControlsNs + "InputAssist.HelperText")?.Value));

        var hintTextBlock = input.Parent!.Elements(WpfNs + "TextBlock")
            .SingleOrDefault(tb => tb.Attribute("Style")?.Value == "{StaticResource FormHintTextStyle}");
        Assert.NotNull(hintTextBlock);
        Assert.Equal(expectedHint, hintTextBlock!.Attribute("Text")?.Value);
    }

    private static XDocument LoadXaml(params string[] relativeSegments) =>
        XDocument.Load(FindRepoFile(relativeSegments));

    private static XElement FindStyleByKey(XElement root, string key) =>
        root.Elements(WpfNs + "Style")
            .Single(s => s.Attribute(XamlNs + "Key")?.Value == key);

    private static string? GetSetterValue(XElement style, string propertyName) =>
        style.Elements(WpfNs + "Setter")
            .SingleOrDefault(s => s.Attribute("Property")?.Value == propertyName)
            ?.Attribute("Value")
            ?.Value;

    private static string FindRepoFile(params string[] relativeSegments)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "BeamScribe.slnx")))
            {
                string path = Path.Combine(new[] { dir.FullName }.Concat(relativeSegments).ToArray());
                if (File.Exists(path))
                {
                    return path;
                }
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate repository file: {Path.Combine(relativeSegments)}");
    }

    private static double ComputeContrastRatio(string hexA, string hexB)
    {
        double l1 = RelativeLuminance(hexA);
        double l2 = RelativeLuminance(hexB);
        double lighter = Math.Max(l1, l2);
        double darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance(string hex)
    {
        string clean = hex.TrimStart('#');
        double r = int.Parse(clean[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
        double g = int.Parse(clean[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
        double b = int.Parse(clean[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;

        static double Linearize(double c) => c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

        return 0.2126 * Linearize(r) + 0.7152 * Linearize(g) + 0.0722 * Linearize(b);
    }
}
