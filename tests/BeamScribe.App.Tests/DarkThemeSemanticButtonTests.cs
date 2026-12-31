using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace BeamScribe.App.Tests;

public class DarkThemeSemanticButtonTests
{
    private static readonly XNamespace WpfNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void SemanticButtonTemplate_DefinesSharedVisualTreeAndDisabledOpacityTrigger()
    {
        var doc = LoadDarkTheme();
        var root = doc.Root!;

        var template = root.Elements(WpfNs + "ControlTemplate")
            .Single(t => t.Attribute(XamlNs + "Key")?.Value == "SemanticButtonTemplate");

        Assert.Equal("Button", template.Attribute("TargetType")?.Value);

        var border = template.Element(WpfNs + "Border");
        Assert.NotNull(border);
        Assert.Equal("Bd", border!.Attribute(XamlNs + "Name")?.Value);
        Assert.Equal("{TemplateBinding Background}", border.Attribute("Background")?.Value);
        Assert.Equal("{TemplateBinding BorderBrush}", border.Attribute("BorderBrush")?.Value);
        Assert.Equal("{TemplateBinding BorderThickness}", border.Attribute("BorderThickness")?.Value);
        Assert.Equal("4", border.Attribute("CornerRadius")?.Value);
        Assert.Equal("{TemplateBinding Padding}", border.Attribute("Padding")?.Value);

        var presenter = border.Element(WpfNs + "ContentPresenter");
        Assert.NotNull(presenter);
        Assert.Equal("{TemplateBinding HorizontalContentAlignment}", presenter!.Attribute("HorizontalAlignment")?.Value);
        Assert.Equal("{TemplateBinding VerticalContentAlignment}", presenter.Attribute("VerticalAlignment")?.Value);
        Assert.Equal("True", presenter.Attribute("RecognizesAccessKey")?.Value);

        var triggers = template.Element(WpfNs + "ControlTemplate.Triggers")?
            .Elements(WpfNs + "Trigger")
            .ToList();
        Assert.NotNull(triggers);
        var disabledTrigger = Assert.Single(triggers!);
        Assert.Equal("IsEnabled", disabledTrigger.Attribute("Property")?.Value);
        Assert.Equal("False", disabledTrigger.Attribute("Value")?.Value);

        var opacitySetter = Assert.Single(disabledTrigger.Elements(WpfNs + "Setter"));
        Assert.Equal("Opacity", opacitySetter.Attribute("Property")?.Value);
        Assert.Equal("0.45", opacitySetter.Attribute("Value")?.Value);
    }

    [Fact]
    public void SuccessButtonTemplate_IsRemovedFromRepository()
    {
        var repoRoot = FindRepoRoot();
        var xamlFiles = Directory.EnumerateFiles(Path.Combine(repoRoot, "src"), "*.xaml", SearchOption.AllDirectories);

        foreach (var file in xamlFiles)
        {
            var content = File.ReadAllText(file);
            Assert.DoesNotContain("SuccessButtonTemplate", content, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("AccentButtonStyle", "{StaticResource AccentBrush}", "#1A8AE0", "{StaticResource AccentHoverBrush}", "#339AF0", "{StaticResource AccentPressedBrush}", "#005A9E")]
    [InlineData("DangerButtonStyle", "{StaticResource DangerBrush}", "#D93B2B", "{StaticResource DangerHoverBrush}", "#E84E3F", "{StaticResource DangerPressedBrush}", "#8F1D13")]
    public void SemanticButtonStyles_UseSharedTemplateAndOrderedStyleTriggers(
        string styleKey,
        string normalBg,
        string normalBorder,
        string hoverBg,
        string hoverBorder,
        string pressedBg,
        string pressedBorder)
    {
        var doc = LoadDarkTheme();
        var style = doc.Root!.Elements(WpfNs + "Style")
            .Single(s => s.Attribute(XamlNs + "Key")?.Value == styleKey);

        Assert.Equal("{StaticResource CompactButtonStyle}", style.Attribute("BasedOn")?.Value);
        Assert.Empty(style.Descendants(WpfNs + "ControlTemplate"));

        var setters = style.Elements(WpfNs + "Setter")
            .ToDictionary(s => s.Attribute("Property")!.Value, s => s.Attribute("Value")?.Value);
        Assert.Equal(normalBg, setters["Background"]);
        Assert.Equal(normalBorder, setters["BorderBrush"]);
        Assert.Equal("1", setters["BorderThickness"]);
        Assert.Equal("{StaticResource SemanticButtonTemplate}", setters["Template"]);

        var triggers = style.Element(WpfNs + "Style.Triggers")?
            .Elements(WpfNs + "Trigger")
            .ToList();
        Assert.NotNull(triggers);
        Assert.Equal(2, triggers!.Count);

        Assert.Equal("IsMouseOver", triggers[0].Attribute("Property")?.Value);
        Assert.Equal("True", triggers[0].Attribute("Value")?.Value);
        AssertSetterValue(triggers[0], "Background", hoverBg);
        AssertSetterValue(triggers[0], "BorderBrush", hoverBorder);

        Assert.Equal("IsPressed", triggers[1].Attribute("Property")?.Value);
        Assert.Equal("True", triggers[1].Attribute("Value")?.Value);
        AssertSetterValue(triggers[1], "Background", pressedBg);
        AssertSetterValue(triggers[1], "BorderBrush", pressedBorder);
    }

    [Theory]
    [InlineData("{Binding Machine.ToggleConnectCommand}", "{Binding Machine.IsConnected}")]
    [InlineData("{Binding Machine.EnableMistCoolantCommand}", "{Binding Machine.IsMistCoolantActive}")]
    [InlineData("{Binding Machine.EnableFloodCoolantCommand}", "{Binding Machine.IsFloodCoolantActive}")]
    public void MainWindow_SuccessButtons_UseSuccessStateButtonStyleAndButtonAssist(
        string commandBinding,
        string activeBinding)
    {
        var darkTheme = LoadDarkTheme();
        var sharedStyle = darkTheme.Root!.Elements(WpfNs + "Style")
            .Single(s => s.Attribute(XamlNs + "Key")?.Value == "SuccessStateButtonStyle");
        Assert.Equal("{StaticResource CompactButtonStyle}", sharedStyle.Attribute("BasedOn")?.Value);

        var sharedTriggersElement = sharedStyle.Element(WpfNs + "Style.Triggers");
        Assert.NotNull(sharedTriggersElement);

        const string assistBinding = "{Binding (controls:ButtonAssist.IsSuccessActive), RelativeSource={RelativeSource Self}}";
        var activeTrigger = sharedTriggersElement!.Elements(WpfNs + "DataTrigger")
            .Single(t => t.Attribute("Binding")?.Value == assistBinding && t.Attribute("Value")?.Value == "True");
        AssertSetterValue(activeTrigger, "Background", "{StaticResource SuccessBrush}");
        AssertSetterValue(activeTrigger, "BorderBrush", "#1EA952");
        AssertSetterValue(activeTrigger, "BorderThickness", "1");
        AssertSetterValue(activeTrigger, "Foreground", "White");
        AssertSetterValue(activeTrigger, "Template", "{StaticResource SemanticButtonTemplate}");

        var multiTriggers = sharedTriggersElement.Elements(WpfNs + "MultiDataTrigger").ToList();
        Assert.Equal(2, multiTriggers.Count);

        AssertMultiDataTrigger(
            multiTriggers[0],
            assistBinding,
            "{Binding IsMouseOver, RelativeSource={RelativeSource Self}}",
            "{StaticResource SuccessHoverBrush}",
            "#2BC464");

        AssertMultiDataTrigger(
            multiTriggers[1],
            assistBinding,
            "{Binding IsPressed, RelativeSource={RelativeSource Self}}",
            "{StaticResource SuccessPressedBrush}",
            "#0F662E");

        XNamespace controlsNs = "clr-namespace:BeamScribe.App.Controls";
        var machinePanel = XDocument.Load(FindRepoFile("src", "BeamScribe.App", "Views", "Shell", "MachinePanelControl.xaml"));
        var button = machinePanel.Descendants(WpfNs + "Button")
            .Single(b => b.Attribute("Command")?.Value == commandBinding);

        Assert.Equal(activeBinding, button.Attribute(controlsNs + "ButtonAssist.IsSuccessActive")?.Value);

        string? styleAttr = button.Attribute("Style")?.Value;
        var inlineStyle = button.Element(WpfNs + "Button.Style")?.Element(WpfNs + "Style");
        Assert.True(
            styleAttr == "{StaticResource SuccessStateButtonStyle}" ||
            inlineStyle?.Attribute("BasedOn")?.Value == "{StaticResource SuccessStateButtonStyle}",
            $"Button '{commandBinding}' must apply or inherit SuccessStateButtonStyle.");
    }

    private static void AssertMultiDataTrigger(
        XElement multiTrigger,
        string expectedStateBinding,
        string expectedInteractionBinding,
        string expectedBackground,
        string expectedBorderBrush)
    {
        var conditions = multiTrigger.Element(WpfNs + "MultiDataTrigger.Conditions")?
            .Elements(WpfNs + "Condition")
            .ToList();
        Assert.NotNull(conditions);
        Assert.Equal(2, conditions!.Count);

        Assert.Contains(conditions, c => c.Attribute("Binding")?.Value == expectedStateBinding && c.Attribute("Value")?.Value == "True");
        Assert.Contains(conditions, c => c.Attribute("Binding")?.Value == expectedInteractionBinding && c.Attribute("Value")?.Value == "True");

        AssertSetterValue(multiTrigger, "Background", expectedBackground);
        AssertSetterValue(multiTrigger, "BorderBrush", expectedBorderBrush);
    }

    private static void AssertSetterValue(XElement container, string property, string expectedValue)
    {
        var setter = container.Elements(WpfNs + "Setter")
            .SingleOrDefault(s => s.Attribute("Property")?.Value == property);
        Assert.NotNull(setter);
        Assert.Equal(expectedValue, setter!.Attribute("Value")?.Value);
    }

    private static XDocument LoadDarkTheme() => XamlTestHelper.LoadMergedDarkTheme();

    private static XDocument LoadMainWindow() => XamlTestHelper.LoadShellAndMainWindowXaml();

    private static string FindRepoFile(params string[] relativeSegments)
    {
        var path = Path.Combine(new[] { FindRepoRoot() }.Concat(relativeSegments).ToArray());
        if (File.Exists(path))
        {
            return path;
        }

        throw new FileNotFoundException($"Could not locate repository file: {Path.Combine(relativeSegments)}");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "BeamScribe.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate BeamScribe.slnx");
    }
}
