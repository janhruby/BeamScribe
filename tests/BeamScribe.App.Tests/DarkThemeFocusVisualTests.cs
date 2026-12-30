using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace BeamScribe.App.Tests;

public class DarkThemeFocusVisualTests
{
    private static readonly XNamespace WpfNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void FocusRingBrushes_AreDefinedAndMeetWcagNonTextContrast()
    {
        var doc = LoadDarkTheme();
        var root = doc.Root!;

        var colors = root.Elements(WpfNs + "Color")
            .ToDictionary(e => e.Attribute(XamlNs + "Key")!.Value, e => e.Value.Trim());
        var brushes = root.Elements(WpfNs + "SolidColorBrush")
            .ToDictionary(e => e.Attribute(XamlNs + "Key")!.Value, e => e.Attribute("Color")!.Value.Trim());

        Assert.True(brushes.TryGetValue("FocusRingOuterBrush", out var outerColorRef));
        Assert.True(brushes.TryGetValue("FocusRingInnerBrush", out var innerColorRef));

        var outerHex = ResolveColorHex(outerColorRef!, colors);
        var innerHex = ResolveColorHex(innerColorRef!, colors);

        Assert.Equal("#FFFFFF", outerHex, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("#202020", innerHex, StringComparer.OrdinalIgnoreCase);

        // WCAG 2.2 SC 1.4.11 requires at least 3:1 non-text contrast against dark and colored surfaces
        Assert.True(ComputeContrastRatio(outerHex, colors["BgPanelColor"]) >= 3.0);
        Assert.True(ComputeContrastRatio(outerHex, colors["AccentColor"]) >= 3.0);
        Assert.True(ComputeContrastRatio(outerHex, colors["DangerColor"]) >= 3.0);
        Assert.True(ComputeContrastRatio(outerHex, colors["SuccessColor"]) >= 3.0);
        Assert.True(ComputeContrastRatio(outerHex, innerHex) >= 3.0);
    }

    [Theory]
    [InlineData("SharedKeyboardFocusVisualStyle", "-2", "2", "1")]
    [InlineData("InsetKeyboardFocusVisualStyle", "1", "2", "1")]
    public void FocusVisualStyles_DefineDualRingTemplateTargetingControl(
        string styleKey,
        string expectedMargin,
        string expectedOuterThickness,
        string expectedInnerThickness)
    {
        var doc = LoadDarkTheme();
        var style = FindStyleByKey(doc.Root!, styleKey);

        Assert.Equal("Control", style.Attribute("TargetType")?.Value);

        var templateSetter = style.Elements(WpfNs + "Setter")
            .Single(s => s.Attribute("Property")?.Value == "Template");
        var template = templateSetter.Descendants(WpfNs + "ControlTemplate").Single();
        Assert.Equal("Control", template.Attribute("TargetType")?.Value);

        var outerBorder = template.Element(WpfNs + "Border");
        Assert.NotNull(outerBorder);
        Assert.Equal(expectedMargin, outerBorder!.Attribute("Margin")?.Value);
        Assert.Equal("{StaticResource FocusRingOuterBrush}", outerBorder.Attribute("BorderBrush")?.Value);
        Assert.Equal(expectedOuterThickness, outerBorder.Attribute("BorderThickness")?.Value);
        Assert.Equal("False", outerBorder.Attribute("IsHitTestVisible")?.Value);

        var innerBorder = outerBorder.Element(WpfNs + "Border");
        Assert.NotNull(innerBorder);
        Assert.Equal("{StaticResource FocusRingInnerBrush}", innerBorder!.Attribute("BorderBrush")?.Value);
        Assert.Equal(expectedInnerThickness, innerBorder.Attribute("BorderThickness")?.Value);
        Assert.Equal("False", innerBorder.Attribute("IsHitTestVisible")?.Value);
    }

    [Theory]
    [InlineData("CompactButtonStyle", "{StaticResource SharedKeyboardFocusVisualStyle}")]
    [InlineData("TitleBarButtonStyle", "{StaticResource InsetKeyboardFocusVisualStyle}")]
    [InlineData("ChromeTopMenuItemStyle", "{StaticResource InsetKeyboardFocusVisualStyle}")]
    [InlineData("ToolStripRadioStyle", "{StaticResource SharedKeyboardFocusVisualStyle}")]
    [InlineData("ToolStripActionButtonStyle", "{StaticResource SharedKeyboardFocusVisualStyle}")]
    [InlineData("PanelTabItemStyle", "{StaticResource SharedKeyboardFocusVisualStyle}")]
    [InlineData("LayerFlagCheckBoxStyle", "{StaticResource InsetKeyboardFocusVisualStyle}")]
    public void NamedInteractiveStyles_ApplyExpectedFocusVisualStyle(string styleKey, string expectedFocusVisual)
    {
        var doc = LoadDarkTheme();
        var style = FindStyleByKey(doc.Root!, styleKey);

        var setter = style.Elements(WpfNs + "Setter")
            .SingleOrDefault(s => s.Attribute("Property")?.Value == "FocusVisualStyle");

        Assert.NotNull(setter);
        Assert.Equal(expectedFocusVisual, setter!.Attribute("Value")?.Value);
    }

    [Fact]
    public void DefaultCheckBoxStyle_AppliesSharedKeyboardFocusVisualStyle()
    {
        var doc = LoadDarkTheme();
        var defaultCheckBoxStyle = doc.Root!.Elements(WpfNs + "Style")
            .Single(s => s.Attribute(XamlNs + "Key") is null && s.Attribute("TargetType")?.Value == "CheckBox");

        var setter = defaultCheckBoxStyle.Elements(WpfNs + "Setter")
            .SingleOrDefault(s => s.Attribute("Property")?.Value == "FocusVisualStyle");

        Assert.NotNull(setter);
        Assert.Equal("{StaticResource SharedKeyboardFocusVisualStyle}", setter!.Attribute("Value")?.Value);
    }

    [Theory]
    [InlineData("AccentButtonStyle", "{StaticResource CompactButtonStyle}")]
    [InlineData("DangerButtonStyle", "{StaticResource CompactButtonStyle}")]
    [InlineData("SuccessStateButtonStyle", "{StaticResource CompactButtonStyle}")]
    [InlineData("TitleBarCloseButtonStyle", "{StaticResource TitleBarButtonStyle}")]
    public void DerivedInteractiveStyles_InheritFocusVisualStyleWithoutClearingIt(string styleKey, string expectedBasedOn)
    {
        var doc = LoadDarkTheme();
        var style = FindStyleByKey(doc.Root!, styleKey);

        Assert.Equal(expectedBasedOn, style.Attribute("BasedOn")?.Value);
        Assert.DoesNotContain(
            style.Elements(WpfNs + "Setter"),
            s => s.Attribute("Property")?.Value == "FocusVisualStyle");
    }

    [Fact]
    public void ChromeTopMenuItemStyle_HasIsKeyboardFocusedBorderFallback()
    {
        var doc = LoadDarkTheme();
        var style = FindStyleByKey(doc.Root!, "ChromeTopMenuItemStyle");

        var border = style.Descendants(WpfNs + "Border")
            .First(b => b.Attribute(XamlNs + "Name")?.Value == "Bd");
        Assert.Equal("Transparent", border.Attribute("BorderBrush")?.Value);
        Assert.Equal("1", border.Attribute("BorderThickness")?.Value);

        var focusTrigger = style.Descendants(WpfNs + "Trigger")
            .SingleOrDefault(t => t.Attribute("Property")?.Value == "IsKeyboardFocused"
                               && t.Attribute("Value")?.Value == "True");
        Assert.NotNull(focusTrigger);

        var borderSetter = focusTrigger!.Elements(WpfNs + "Setter")
            .SingleOrDefault(s => s.Attribute("TargetName")?.Value == "Bd"
                               && s.Attribute("Property")?.Value == "BorderBrush");
        Assert.NotNull(borderSetter);
        Assert.Equal("{StaticResource FocusRingOuterBrush}", borderSetter!.Attribute("Value")?.Value);
    }

    [Fact]
    public void MainWindow_ConnectDisconnectButton_InheritsCompactButtonStyleWithoutOverridingFocusVisual()
    {
        var mainWindow = LoadMainWindow();
        var connectButton = mainWindow.Descendants(WpfNs + "Button")
            .Single(b => b.Attribute("Command")?.Value == "{Binding Machine.ToggleConnectCommand}");

        var inlineStyle = connectButton.Element(WpfNs + "Button.Style")?.Element(WpfNs + "Style");
        Assert.NotNull(inlineStyle);
        Assert.Equal("{StaticResource SuccessStateButtonStyle}", inlineStyle!.Attribute("BasedOn")?.Value);
        Assert.DoesNotContain(
            inlineStyle.Descendants(WpfNs + "Setter"),
            s => s.Attribute("Property")?.Value == "FocusVisualStyle");
    }

    private static XDocument LoadDarkTheme() => XamlTestHelper.LoadMergedDarkTheme();

    private static XDocument LoadMainWindow() => XamlTestHelper.LoadShellAndMainWindowXaml();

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
                var path = Path.Combine(new[] { dir.FullName }.Concat(relativeSegments).ToArray());
                if (File.Exists(path))
                {
                    return path;
                }
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate repository file: {Path.Combine(relativeSegments)}");
    }

    private static string ResolveColorHex(string colorValue, IReadOnlyDictionary<string, string> colors)
    {
        const string prefix = "{StaticResource ";
        if (colorValue.StartsWith(prefix, StringComparison.Ordinal) && colorValue.EndsWith('}'))
        {
            var key = colorValue[prefix.Length..^1].Trim();
            return colors[key];
        }

        return colorValue;
    }

    private static double ComputeContrastRatio(string hexA, string hexB)
    {
        var l1 = RelativeLuminance(hexA);
        var l2 = RelativeLuminance(hexB);
        var lighter = Math.Max(l1, l2);
        var darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance(string hex)
    {
        var clean = hex.TrimStart('#');
        var r = int.Parse(clean[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
        var g = int.Parse(clean[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
        var b = int.Parse(clean[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;

        static double Linearize(double c) => c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

        return 0.2126 * Linearize(r) + 0.7152 * Linearize(g) + 0.0722 * Linearize(b);
    }
}
