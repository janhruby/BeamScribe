using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using BeamScribe.App.Theme;
using SkiaSharp;

namespace BeamScribe.App.Tests;

public class DarkThemeContrastTests
{
    private static readonly XNamespace WpfNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Theory]
    [InlineData("SuccessColor")]
    [InlineData("SuccessHoverColor")]
    [InlineData("SuccessPressedColor")]
    [InlineData("AccentColor")]
    [InlineData("AccentHoverColor")]
    [InlineData("AccentPressedColor")]
    public void SemanticButtonColors_MeetWcagAaWhiteTextContrast(string colorKey)
    {
        var colors = LoadDarkThemeColors();
        double ratio = ComputeContrastRatio("#FFFFFF", colors[colorKey]);
        Assert.True(ratio >= 4.5, $"{colorKey} ({colors[colorKey]}) with #FFFFFF contrast was {ratio:F2}:1 (expected >= 4.5:1).");
    }

    [Theory]
    [InlineData("SuccessColor", "BgPanelColor")]
    [InlineData("SuccessColor", "BgWindowColor")]
    [InlineData("AccentHoverColor", "BgPanelColor")]
    [InlineData("AccentHoverColor", "BgWindowColor")]
    public void StatusIndicatorColors_MeetWcagAaNonTextContrastOnDarkSurfaces(string foregroundKey, string surfaceKey)
    {
        var colors = LoadDarkThemeColors();
        double ratio = ComputeContrastRatio(colors[foregroundKey], colors[surfaceKey]);
        Assert.True(ratio >= 3.0, $"{foregroundKey} ({colors[foregroundKey]}) on {surfaceKey} ({colors[surfaceKey]}) contrast was {ratio:F2}:1 (expected >= 3.0:1).");
    }

    [Fact]
    public void ControlBorderTokens_AreDefinedAppliedAndMeetWcagAaNonTextContrast()
    {
        var doc = LoadDarkTheme();
        var root = doc.Root!;
        var colors = LoadDarkThemeColors(root);
        var brushes = LoadDarkThemeBrushes(root);

        Assert.Equal("#828282", colors["ControlBorderColor"], StringComparer.OrdinalIgnoreCase);
        Assert.Equal("#9CA3AF", colors["ControlBorderHoverColor"], StringComparer.OrdinalIgnoreCase);
        Assert.Equal("{StaticResource ControlBorderColor}", brushes["ControlBorderBrush"]);
        Assert.Equal("{StaticResource ControlBorderHoverColor}", brushes["ControlBorderHoverBrush"]);

        string borderHex = colors["ControlBorderColor"];
        Assert.True(ComputeContrastRatio(borderHex, colors["BgControlColor"]) >= 3.0);
        Assert.True(ComputeContrastRatio(borderHex, colors["BgPanelColor"]) >= 3.0);
        Assert.True(ComputeContrastRatio(borderHex, colors["BgWindowColor"]) >= 3.0);
        Assert.True(ComputeContrastRatio(borderHex, "#1F1F1F") >= 3.0);

        string hoverHex = colors["ControlBorderHoverColor"];
        Assert.True(ComputeContrastRatio(hoverHex, "#343434") >= 3.0);
        Assert.True(ComputeContrastRatio(hoverHex, "#1E1E1E") >= 3.0);
        Assert.True(ComputeContrastRatio(hoverHex, "#1F1F1F") >= 3.0);

        // CompactTextBoxStyle
        var textBoxStyle = FindStyleByKey(root, "CompactTextBoxStyle");
        var textBoxBorderSetter = textBoxStyle.Elements(WpfNs + "Setter")
            .Single(s => s.Attribute("Property")?.Value == "BorderBrush");
        Assert.Equal("{StaticResource ControlBorderBrush}", textBoxBorderSetter.Attribute("Value")?.Value);

        var textBoxTriggers = textBoxStyle.Descendants(WpfNs + "ControlTemplate.Triggers").Elements(WpfNs + "Trigger").ToList();
        AssertTriggerSetter(textBoxTriggers, "IsMouseOver", "Bd", "BorderBrush", "{StaticResource ControlBorderHoverBrush}");
        AssertTriggerSetter(textBoxTriggers, "IsKeyboardFocused", "Bd", "BorderBrush", "{StaticResource ControlBorderHoverBrush}");

        // Default CheckBox style
        var defaultCheckBoxStyle = root.Elements(WpfNs + "Style")
            .Single(s => s.Attribute(XamlNs + "Key") is null && s.Attribute("TargetType")?.Value == "CheckBox");
        var defaultCheckBoxBorder = defaultCheckBoxStyle.Descendants(WpfNs + "Border")
            .First(b => b.Attribute(XamlNs + "Name")?.Value == "Box");
        Assert.Equal("{StaticResource ControlBorderBrush}", defaultCheckBoxBorder.Attribute("BorderBrush")?.Value);
        var defaultCheckBoxTriggers = defaultCheckBoxStyle.Descendants(WpfNs + "ControlTemplate.Triggers").Elements(WpfNs + "Trigger").ToList();
        AssertTriggerSetter(defaultCheckBoxTriggers, "IsMouseOver", "Box", "BorderBrush", "{StaticResource ControlBorderHoverBrush}");

        // LayerFlagCheckBoxStyle
        var layerCheckBoxStyle = FindStyleByKey(root, "LayerFlagCheckBoxStyle");
        var layerCheckBoxBorder = layerCheckBoxStyle.Descendants(WpfNs + "Border")
            .First(b => b.Attribute(XamlNs + "Name")?.Value == "Box");
        Assert.Equal("{StaticResource ControlBorderBrush}", layerCheckBoxBorder.Attribute("BorderBrush")?.Value);
        var layerCheckBoxTriggers = layerCheckBoxStyle.Descendants(WpfNs + "ControlTemplate.Triggers").Elements(WpfNs + "Trigger").ToList();
        AssertTriggerSetter(layerCheckBoxTriggers, "IsMouseOver", "Box", "BorderBrush", "{StaticResource ControlBorderHoverBrush}");
    }

    [Fact]
    public void ChromeTopMenuItemStyle_HighlightAndOpenStatesMeetWcagAaContrast()
    {
        var doc = LoadDarkTheme();
        var root = doc.Root!;
        var colors = LoadDarkThemeColors(root);

        var style = FindStyleByKey(root, "ChromeTopMenuItemStyle");
        var triggers = style.Descendants(WpfNs + "ControlTemplate.Triggers").Elements(WpfNs + "Trigger").ToList();

        AssertTriggerSetter(triggers, "IsHighlighted", "Bd", "Background", "{StaticResource AccentBrush}");
        AssertTriggerSetter(triggers, "IsHighlighted", null, "Foreground", "#FFFFFF");
        AssertTriggerSetter(triggers, "IsSubmenuOpen", "Bd", "Background", "{StaticResource AccentBrush}");
        AssertTriggerSetter(triggers, "IsSubmenuOpen", null, "Foreground", "#FFFFFF");

        string accentHex = colors["AccentColor"];
        Assert.True(ComputeContrastRatio(accentHex, colors["BgWindowColor"]) >= 3.0);
        Assert.True(ComputeContrastRatio("#FFFFFF", accentHex) >= 4.5);
    }

    [Fact]
    public void ToolpathPalette_TravelAndOverscanMeetWcagAaNonTextContrastOverBedFill()
    {
        Assert.Equal(new SKColor(0xF4, 0xF5, 0xF7), ToolpathPalette.BedFillColor);
        Assert.Equal(new SKColor(0xB9, 0x1C, 0x1C, 0xD9), ToolpathPalette.TravelColor);
        Assert.Equal(new SKColor(0x4B, 0x55, 0x63, 0xE6), ToolpathPalette.OverscanColor);

        double travelRatio = ComputeCompositedContrastRatio(ToolpathPalette.TravelColor, ToolpathPalette.BedFillColor);
        double overscanRatio = ComputeCompositedContrastRatio(ToolpathPalette.OverscanColor, ToolpathPalette.BedFillColor);

        Assert.True(travelRatio >= 3.0, $"Travel contrast over bed fill was {travelRatio:F2}:1 (expected >= 3.0:1).");
        Assert.True(overscanRatio >= 3.0, $"Overscan contrast over bed fill was {overscanRatio:F2}:1 (expected >= 3.0:1).");
    }

    [Theory]
    [InlineData("src/BeamScribe.App/Controls/CanvasRenderer.cs")]
    [InlineData("src/BeamScribe.App/Views/GCodePreviewWindow.xaml.cs")]
    public void ToolpathRenderers_ConsumeSharedToolpathPalette(string relativePath)
    {
        string content = File.ReadAllText(FindRepoFile(relativePath.Split('/')));
        Assert.Contains("ToolpathPalette.BedFillColor", content, StringComparison.Ordinal);
        Assert.Contains("ToolpathPalette.TravelColor", content, StringComparison.Ordinal);
        Assert.Contains("ToolpathPalette.OverscanColor", content, StringComparison.Ordinal);
        Assert.Contains("ToolpathPalette.CreateTravelDashEffect(", content, StringComparison.Ordinal);
    }

    [Fact]
    public void ToolpathPalette_CreateTravelDashEffect_CreatesEffectAndValidatesScale()
    {
        using var defaultEffect = ToolpathPalette.CreateTravelDashEffect();
        using var scaledEffect = ToolpathPalette.CreateTravelDashEffect(2.5f);

        Assert.NotNull(defaultEffect);
        Assert.NotNull(scaledEffect);
        Assert.Throws<ArgumentOutOfRangeException>(() => ToolpathPalette.CreateTravelDashEffect(0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => ToolpathPalette.CreateTravelDashEffect(-1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => ToolpathPalette.CreateTravelDashEffect(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => ToolpathPalette.CreateTravelDashEffect(float.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => ToolpathPalette.CreateTravelDashEffect(float.Epsilon));
    }

    private static void AssertTriggerSetter(
        IEnumerable<XElement> triggers,
        string triggerProperty,
        string? targetName,
        string setterProperty,
        string expectedValue)
    {
        var trigger = triggers.Single(t =>
            t.Attribute("Property")?.Value == triggerProperty
            && t.Attribute("Value")?.Value == "True");

        var setter = trigger.Elements(WpfNs + "Setter")
            .SingleOrDefault(s =>
                s.Attribute("TargetName")?.Value == targetName
                && s.Attribute("Property")?.Value == setterProperty);

        Assert.NotNull(setter);
        Assert.Equal(expectedValue, setter!.Attribute("Value")?.Value);
    }

    private static XDocument LoadDarkTheme() =>
        XDocument.Load(FindRepoFile("src", "BeamScribe.App", "Theme", "DarkTheme.xaml"));

    private static Dictionary<string, string> LoadDarkThemeColors(XElement? root = null)
    {
        root ??= LoadDarkTheme().Root!;
        return root.Elements(WpfNs + "Color")
            .ToDictionary(e => e.Attribute(XamlNs + "Key")!.Value, e => e.Value.Trim());
    }

    private static Dictionary<string, string> LoadDarkThemeBrushes(XElement root) =>
        root.Elements(WpfNs + "SolidColorBrush")
            .ToDictionary(e => e.Attribute(XamlNs + "Key")!.Value, e => e.Attribute("Color")!.Value.Trim());

    private static XElement FindStyleByKey(XElement root, string key) =>
        root.Elements(WpfNs + "Style")
            .Single(s => s.Attribute(XamlNs + "Key")?.Value == key);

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

    private static double ComputeCompositedContrastRatio(SKColor foreground, SKColor background)
    {
        double alpha = foreground.Alpha / 255.0;
        double r = (alpha * foreground.Red + (1.0 - alpha) * background.Red) / 255.0;
        double g = (alpha * foreground.Green + (1.0 - alpha) * background.Green) / 255.0;
        double b = (alpha * foreground.Blue + (1.0 - alpha) * background.Blue) / 255.0;

        double l1 = RelativeLuminance(r, g, b);
        double l2 = RelativeLuminance(background.Red / 255.0, background.Green / 255.0, background.Blue / 255.0);
        double lighter = Math.Max(l1, l2);
        double darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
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
        return RelativeLuminance(r, g, b);
    }

    private static double RelativeLuminance(double r, double g, double b)
    {
        static double Linearize(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        return 0.2126 * Linearize(r) + 0.7152 * Linearize(g) + 0.0722 * Linearize(b);
    }
}
