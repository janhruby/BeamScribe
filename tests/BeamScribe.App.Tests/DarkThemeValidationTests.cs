using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using BeamScribe.App.Controls;
using BeamScribe.App.ViewModels;

namespace BeamScribe.App.Tests;

public class DarkThemeValidationTests
{
    private static readonly XNamespace WpfNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace ControlsNs = "clr-namespace:BeamScribe.App.Controls";

    [Fact]
    public void CompactTextBoxStyle_UsesAccessibleErrorTemplateAndExposesErrorMetadata()
    {
        var doc = XamlTestHelper.LoadMergedDarkTheme();
        var root = doc.Root!;

        var errorTemplate = root.Elements(WpfNs + "ControlTemplate")
            .SingleOrDefault(t => t.Attribute(XamlNs + "Key")?.Value == "AccessibleInputErrorTemplate");
        Assert.NotNull(errorTemplate);
        Assert.Contains(errorTemplate!.Descendants(WpfNs + "AdornedElementPlaceholder"), _ => true);
        Assert.Contains(
            errorTemplate.Descendants(WpfNs + "Border"),
            b => b.Attribute("BorderBrush")?.Value == "{StaticResource DangerBorderBrush}");
        Assert.Contains(
            errorTemplate.Descendants(WpfNs + "TextBlock"),
            tb => tb.Attribute("Text")?.Value == "!");

        var style = root.Elements(WpfNs + "Style")
            .Single(s => s.Attribute(XamlNs + "Key")?.Value == "CompactTextBoxStyle");

        var errorTemplateSetter = style.Elements(WpfNs + "Setter")
            .SingleOrDefault(s => s.Attribute("Property")?.Value == "Validation.ErrorTemplate");
        Assert.NotNull(errorTemplateSetter);
        Assert.Equal("{StaticResource AccessibleInputErrorTemplate}", errorTemplateSetter!.Attribute("Value")?.Value);

        var styleTriggers = style.Element(WpfNs + "Style.Triggers");
        Assert.NotNull(styleTriggers);
        var hasErrorStyleTrigger = styleTriggers!.Elements(WpfNs + "Trigger")
            .SingleOrDefault(t => t.Attribute("Property")?.Value == "Validation.HasError"
                               && t.Attribute("Value")?.Value == "True");
        Assert.NotNull(hasErrorStyleTrigger);

        var toolTipSetter = hasErrorStyleTrigger!.Elements(WpfNs + "Setter")
            .SingleOrDefault(s => s.Attribute("Property")?.Value == "ToolTip");
        var helpTextSetter = hasErrorStyleTrigger.Elements(WpfNs + "Setter")
            .SingleOrDefault(s => s.Attribute("Property")?.Value == "AutomationProperties.HelpText");
        Assert.NotNull(toolTipSetter);
        Assert.NotNull(helpTextSetter);
        Assert.Contains("Validation.Errors", toolTipSetter!.Attribute("Value")?.Value ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("Validation.Errors", helpTextSetter!.Attribute("Value")?.Value ?? string.Empty, StringComparison.Ordinal);

        var templateHasErrorTrigger = style.Descendants(WpfNs + "ControlTemplate.Triggers")
            .Elements(WpfNs + "Trigger")
            .SingleOrDefault(t => t.Attribute("Property")?.Value == "Validation.HasError"
                               && t.Attribute("Value")?.Value == "True");
        Assert.NotNull(templateHasErrorTrigger);
        Assert.Contains(
            templateHasErrorTrigger!.Elements(WpfNs + "Setter"),
            s => s.Attribute("TargetName")?.Value == "Bd"
                 && s.Attribute("Property")?.Value == "BorderBrush"
                 && s.Attribute("Value")?.Value == "{StaticResource DangerBorderBrush}");
    }

    [Fact]
    public void DangerTextColor_MeetsWcagAaTextContrastOnDarkSurfaces()
    {
        var doc = XamlTestHelper.LoadMergedDarkTheme();
        var colors = doc.Root!.Elements(WpfNs + "Color")
            .ToDictionary(e => e.Attribute(XamlNs + "Key")!.Value, e => e.Value.Trim());

        string dangerText = colors["DangerTextColor"];
        Assert.True(ComputeContrastRatio(dangerText, colors["BgWindowColor"]) >= 4.5);
        Assert.True(ComputeContrastRatio(dangerText, colors["BgPanelColor"]) >= 4.5);
        Assert.True(ComputeContrastRatio(dangerText, colors["DangerSurfaceColor"]) >= 4.5);
    }

    [Theory]
    [InlineData("src/BeamScribe.App/Views/Shell/StatusBarControl.xaml", "TransformValidationSummaryText")]
    [InlineData("src/BeamScribe.App/Controls/ValidationSummaryBanner.xaml", "ErrorSummaryText")]
    public void Views_ExposeAssertiveLiveRegionForValidationSummaries(string relativePath, string expectedElementName)
    {
        var doc = LoadXaml(relativePath.Split('/'));
        var liveRegion = doc.Descendants(WpfNs + "TextBlock")
            .SingleOrDefault(tb => tb.Attribute(XamlNs + "Name")?.Value == expectedElementName);

        Assert.NotNull(liveRegion);
        Assert.Equal("Assertive", liveRegion!.Attribute("AutomationProperties.LiveSetting")?.Value);
    }

    [Fact]
    public void ValidationSummaryBanner_BindsAccessibleNameAndValidationState()
    {
        var doc = LoadXaml("src", "BeamScribe.App", "Controls", "ValidationSummaryBanner.xaml");
        var bannerBorder = doc.Root!.Element(WpfNs + "Border");
        Assert.NotNull(bannerBorder);
        Assert.Equal("{StaticResource ErrorSummaryBannerStyle}", bannerBorder!.Attribute("Style")?.Value);
        Assert.Equal("{Binding HasValidationErrors, Converter={StaticResource BoolToVis}}", bannerBorder.Attribute("Visibility")?.Value);

        var summaryText = doc.Descendants(WpfNs + "TextBlock")
            .Single(tb => tb.Attribute(XamlNs + "Name")?.Value == "ErrorSummaryText");
        Assert.Equal("{Binding ValidationSummary}", summaryText.Attribute("Text")?.Value);
        Assert.Equal("Assertive", summaryText.Attribute("AutomationProperties.LiveSetting")?.Value);
        Assert.Contains("SummaryName", summaryText.Attribute("AutomationProperties.Name")?.Value ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal("Validation error summary", ValidationSummaryBanner.DefaultSummaryName);
    }

    [Theory]
    [InlineData("src/BeamScribe.App/Views/GridArrayDialog.xaml", "Validation error summary")]
    [InlineData("src/BeamScribe.App/Views/OffsetDialog.xaml", "Validation error summary")]
    [InlineData("src/BeamScribe.App/Views/TextDialog.xaml", "Validation error summary")]
    [InlineData("src/BeamScribe.App/Views/MachineSettingsDialog.xaml", "Machine profile validation error summary")]
    [InlineData("src/BeamScribe.App/Views/PresetsDialog.xaml", "Preset validation error summary")]
    public void ValidatedDialogs_HostValidationSummaryBannerWithExpectedAccessibleName(
        string relativePath,
        string expectedAccessibleName)
    {
        var doc = LoadXaml(relativePath.Split('/'));
        var banner = doc.Descendants(ControlsNs + "ValidationSummaryBanner").SingleOrDefault();

        Assert.NotNull(banner);
        Assert.Equal("ErrorSummaryBanner", banner!.Attribute(XamlNs + "Name")?.Value);
        Assert.Equal("0", banner.Attribute("Grid.Row")?.Value);
        Assert.Equal("2", banner.Attribute("Grid.ColumnSpan")?.Value);

        string effectiveName = banner.Attribute("SummaryName")?.Value ?? ValidationSummaryBanner.DefaultSummaryName;
        Assert.Equal(expectedAccessibleName, effectiveName);
    }

    [Fact]
    public void BoolToVisConverter_IsDeclaredOnlyInAppXaml()
    {
        var appDoc = LoadXaml("src", "BeamScribe.App", "App.xaml");
        var appConverters = appDoc.Descendants(WpfNs + "BooleanToVisibilityConverter")
            .Where(e => e.Attribute(XamlNs + "Key")?.Value == "BoolToVis")
            .ToList();
        Assert.Single(appConverters);

        string appRoot = Path.GetDirectoryName(FindRepoFile("src", "BeamScribe.App", "App.xaml"))!;
        string appXamlPath = Path.GetFullPath(Path.Combine(appRoot, "App.xaml"));

        foreach (string xamlFile in Directory.EnumerateFiles(appRoot, "*.xaml", SearchOption.AllDirectories))
        {
            if (string.Equals(Path.GetFullPath(xamlFile), appXamlPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var doc = XDocument.Load(xamlFile);
            Assert.Empty(doc.Descendants(WpfNs + "BooleanToVisibilityConverter"));
            Assert.DoesNotContain(
                doc.Descendants(),
                e => e.Attribute(XamlNs + "Key")?.Value == "BoolToVis");
        }
    }

    [Theory]
    [InlineData("src/BeamScribe.App/Views/GridArrayDialog.xaml.cs")]
    [InlineData("src/BeamScribe.App/Views/OffsetDialog.xaml.cs")]
    [InlineData("src/BeamScribe.App/Views/TextDialog.xaml.cs")]
    public void ModalDialogs_DoNotUseMessageBoxShowForValidation(string relativePath)
    {
        string content = File.ReadAllText(FindRepoFile(relativePath.Split('/')));
        Assert.DoesNotContain("MessageBox.Show", content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("src/BeamScribe.App/Views/MachineSettingsDialog.xaml", "src/BeamScribe.App/Views/MachineSettingsDialog.xaml.cs", typeof(MachineProfileEditorViewModel), 15)]
    [InlineData("src/BeamScribe.App/Views/PresetsDialog.xaml", "src/BeamScribe.App/Views/PresetsDialog.xaml.cs", typeof(CuttingPresetEditorViewModel), 11)]
    [InlineData("src/BeamScribe.App/Views/GridArrayDialog.xaml", "src/BeamScribe.App/Views/GridArrayDialog.xaml.cs", typeof(GridArrayDialogViewModel), 4)]
    [InlineData("src/BeamScribe.App/Views/TextDialog.xaml", "src/BeamScribe.App/Views/TextDialog.xaml.cs", typeof(TextDialogViewModel), 2)]
    [InlineData("src/BeamScribe.App/Views/OffsetDialog.xaml", "src/BeamScribe.App/Views/OffsetDialog.xaml.cs", typeof(OffsetDialogViewModel), 1)]
    public void ValidatedDialogs_ValidationAssistFieldNames_MatchViewModelProperties(
        string xamlRelativePath,
        string codeBehindRelativePath,
        Type viewModelType,
        int expectedFieldCount)
    {
        var doc = LoadXaml(xamlRelativePath.Split('/'));
        XName fieldNameAttr = ControlsNs + "ValidationAssist.FieldName";

        var fieldNames = doc.Descendants()
            .Select(el => el.Attribute(fieldNameAttr)?.Value)
            .Where(v => v is not null)
            .Select(v => v!)
            .ToList();

        Assert.Equal(expectedFieldCount, fieldNames.Count);
        Assert.Equal(expectedFieldCount, fieldNames.Distinct(StringComparer.Ordinal).Count());

        foreach (string fieldName in fieldNames)
        {
            Assert.False(string.IsNullOrWhiteSpace(fieldName));
            PropertyInfo? property = viewModelType.GetProperty(fieldName, BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(property);
        }

        Assert.DoesNotContain(doc.Descendants(), el => el.Attribute("LostFocus") is not null);

        string codeBehind = File.ReadAllText(FindRepoFile(codeBehindRelativePath.Split('/')));
        Assert.Contains("ValidationAssist.AnnounceAndFocusFirstInvalid", codeBehind, StringComparison.Ordinal);
        Assert.DoesNotContain("OnFieldLostFocus", codeBehind, StringComparison.Ordinal);
        Assert.DoesNotContain("FocusFirstInvalidControl", codeBehind, StringComparison.Ordinal);
    }

    private static XDocument LoadXaml(params string[] relativeSegments) =>
        XDocument.Load(FindRepoFile(relativeSegments));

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
