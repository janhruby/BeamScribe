using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BeamScribe.App.Tests;

public class XamlLabelInNameTests
{
    private static readonly XNamespace WpfNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static readonly HashSet<string> InteractiveInputElements = new(StringComparer.Ordinal)
    {
        "TextBox",
        "ComboBox",
        "CheckBox",
        "RadioButton",
        "Slider",
        "ListBox",
        "PasswordBox",
    };

    [Fact]
    public void OffsetDialog_CornerStyleLabel_MatchesAccessibleNameAndAutoSizesColumn()
    {
        var doc = LoadXaml("src", "BeamScribe.App", "Views", "OffsetDialog.xaml");
        var root = doc.Root!;

        var firstColumn = root.Element(WpfNs + "Grid")?
            .Element(WpfNs + "Grid.ColumnDefinitions")?
            .Elements(WpfNs + "ColumnDefinition")
            .FirstOrDefault();
        Assert.NotNull(firstColumn);
        Assert.Equal("Auto", firstColumn!.Attribute("Width")?.Value);
        Assert.Equal("90", firstColumn.Attribute("MinWidth")?.Value);

        var combo = root.Descendants(WpfNs + "ComboBox")
            .Single(c => c.Attribute(XamlNs + "Name")?.Value == "CornerStyleCombo");
        var label = root.Descendants(WpfNs + "Label")
            .Single(l => l.Attribute("Target")?.Value == "{Binding ElementName=CornerStyleCombo}");

        string? labelContent = label.Attribute("Content")?.Value;
        string? accessibleName = combo.Attribute("AutomationProperties.Name")?.Value;

        Assert.Equal("Corner style:", labelContent);
        Assert.Equal("{StaticResource FormFieldLabelStyle}", label.Attribute("Style")?.Value);
        Assert.Equal("Corner style", accessibleName);
        Assert.StartsWith(NormalizeLabelText(labelContent!), NormalizeAccessibleName(accessibleName!), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("NumWBox", "Width:", "Width (mm)")]
    [InlineData("NumHBox", "Height:", "Height (mm)")]
    [InlineData("NumRotBox", "Rotation:", "Rotation (degrees)")]
    public void MainWindowTransformInputs_UseTargetedLabelsMatchingStartOfAccessibleName(
        string elementName,
        string expectedLabelContent,
        string expectedAccessibleName)
    {
        var doc = LoadXaml("src", "BeamScribe.App", "MainWindow.xaml");
        var root = doc.Root!;

        var textBox = root.Descendants(WpfNs + "TextBox")
            .Single(tb => tb.Attribute(XamlNs + "Name")?.Value == elementName);
        var label = root.Descendants(WpfNs + "Label")
            .Single(l => l.Attribute("Target")?.Value == $"{{Binding ElementName={elementName}}}");

        string? labelContent = label.Attribute("Content")?.Value;
        string? accessibleName = textBox.Attribute("AutomationProperties.Name")?.Value;

        Assert.Equal(expectedLabelContent, labelContent);
        Assert.Equal("{StaticResource FormFieldLabelStyle}", label.Attribute("Style")?.Value);
        Assert.Equal(expectedAccessibleName, accessibleName);
        Assert.StartsWith(NormalizeLabelText(labelContent!), NormalizeAccessibleName(accessibleName!), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AllViews_LabeledInputsWithAutomationName_ContainVisibleLabelAsWholeWords()
    {
        var viewPaths = GetAllViewXamlPaths();
        Assert.NotEmpty(viewPaths);

        int checkedCount = 0;
        var failures = new List<string>();

        foreach (string path in viewPaths)
        {
            var doc = XDocument.Load(path);
            var root = doc.Root!;
            string relativePath = Path.GetRelativePath(FindRepoRoot(), path);

            var inputsWithAutomationName = root.Descendants()
                .Where(IsInteractiveInput)
                .Where(e => !string.IsNullOrWhiteSpace(e.Attribute("AutomationProperties.Name")?.Value))
                .ToList();

            foreach (var input in inputsWithAutomationName)
            {
                string accessibleName = input.Attribute("AutomationProperties.Name")!.Value;
                string controlId = input.Attribute(XamlNs + "Name")?.Value ?? input.Name.LocalName;
                string? rawLabel = ResolveVisibleLabel(root, input);

                if (string.IsNullOrWhiteSpace(rawLabel))
                {
                    failures.Add($"{relativePath}: Control '{controlId}' (AutomationProperties.Name='{accessibleName}') has no resolvable visible label.");
                    continue;
                }

                checkedCount++;
                string normalizedLabel = NormalizeLabelText(rawLabel);
                string normalizedName = NormalizeAccessibleName(accessibleName);

                if (!ContainsWholeWords(normalizedName, normalizedLabel))
                {
                    failures.Add(
                        $"{relativePath}: Control '{controlId}' has visible label '{rawLabel}' (normalized '{normalizedLabel}') " +
                        $"which is not contained as whole words in AutomationProperties.Name '{accessibleName}'.");
                }
            }
        }

        Assert.True(checkedCount >= 30, $"Expected to verify at least 30 labeled input controls across views, but only found {checkedCount}.");
        Assert.Empty(failures);
    }

    [Theory]
    [InlineData("Width:", "Width (mm)", true)]
    [InlineData("_Width:", "Width (mm)", true)]
    [InlineData("Corner style:", "Corner style", true)]
    [InlineData("X:", "X position (mm)", true)]
    [InlineData("Height (mm):", "Font height (mm)", true)]
    [InlineData("%   Speed:", "Frame Speed (mm/min)", true)]
    [InlineData("W:", "Width (mm)", false)]
    [InlineData("H:", "Height (mm)", false)]
    [InlineData("Rot°:", "Rotation (degrees)", false)]
    [InlineData("Corners:", "Corner style", false)]
    public void LabelInNameMatcher_EnforcesWholeWordContainmentAfterNormalization(
        string visibleLabel,
        string accessibleName,
        bool expectedMatch)
    {
        string normalizedLabel = NormalizeLabelText(visibleLabel);
        string normalizedName = NormalizeAccessibleName(accessibleName);

        Assert.Equal(expectedMatch, ContainsWholeWords(normalizedName, normalizedLabel));
    }

    private static bool IsInteractiveInput(XElement element) =>
        element.Name.Namespace == WpfNs
        && InteractiveInputElements.Contains(element.Name.LocalName);

    private static string? ResolveVisibleLabel(XElement root, XElement input)
    {
        string? elementName = input.Attribute(XamlNs + "Name")?.Value;
        if (!string.IsNullOrWhiteSpace(elementName))
        {
            var targetedLabel = root.Descendants(WpfNs + "Label")
                .FirstOrDefault(l => l.Attribute("Target")?.Value == $"{{Binding ElementName={elementName}}}");
            string? targetedContent = GetLiteralLabelText(targetedLabel);
            if (!string.IsNullOrWhiteSpace(targetedContent))
            {
                return targetedContent;
            }
        }

        var precedingSibling = input.ElementsBeforeSelf().LastOrDefault();
        if (precedingSibling is not null && IsLabelOrTextBlock(precedingSibling))
        {
            string? siblingText = GetLiteralLabelText(precedingSibling);
            if (!string.IsNullOrWhiteSpace(siblingText))
            {
                return siblingText;
            }
        }

        return ResolveGridRowLabel(input);
    }

    private static string? ResolveGridRowLabel(XElement input)
    {
        for (var current = input; current.Parent is not null; current = current.Parent)
        {
            if (current.Parent.Name != WpfNs + "Grid")
            {
                continue;
            }

            string? row = current.Attribute("Grid.Row")?.Value;
            string? column = current.Attribute("Grid.Column")?.Value;
            if (string.IsNullOrWhiteSpace(row) || column != "1")
            {
                continue;
            }

            var firstInputInCell = current.DescendantsAndSelf().FirstOrDefault(IsInteractiveInput);
            if (!ReferenceEquals(firstInputInCell, input))
            {
                return null;
            }

            var rowLabel = current.Parent.Elements()
                .FirstOrDefault(e =>
                    IsLabelOrTextBlock(e)
                    && e.Attribute("Grid.Row")?.Value == row
                    && e.Attribute("Grid.Column")?.Value == "0");

            string? rowLabelText = GetLiteralLabelText(rowLabel);
            if (string.IsNullOrWhiteSpace(rowLabelText))
            {
                return null;
            }

            int compoundSeparatorIndex = rowLabelText.IndexOf(" / ", StringComparison.Ordinal);
            return compoundSeparatorIndex >= 0
                ? rowLabelText[..compoundSeparatorIndex]
                : rowLabelText;
        }

        return null;
    }

    private static bool IsLabelOrTextBlock(XElement element) =>
        element.Name == WpfNs + "Label" || element.Name == WpfNs + "TextBlock";

    private static string? GetLiteralLabelText(XElement? element)
    {
        if (element is null)
        {
            return null;
        }

        string? value = element.Name == WpfNs + "Label"
            ? element.Attribute("Content")?.Value
            : element.Attribute("Text")?.Value;

        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        return trimmed.StartsWith('{') && trimmed.EndsWith('}') ? null : trimmed;
    }

    private static string NormalizeLabelText(string text)
    {
        string unescaped = Regex.Replace(text, "_(.)", "$1");
        string withoutLeadingUnit = Regex.Replace(unescaped.Trim(), @"^[^\p{L}\p{N}]+\s+", string.Empty);
        string withoutTrailingColon = withoutLeadingUnit.TrimEnd(':').Trim();
        return Regex.Replace(withoutTrailingColon, @"\s+", " ");
    }

    private static string NormalizeAccessibleName(string text) =>
        Regex.Replace(text.Trim(), @"\s+", " ");

    private static bool ContainsWholeWords(string accessibleName, string normalizedLabel)
    {
        if (string.IsNullOrEmpty(normalizedLabel))
        {
            return false;
        }

        string escaped = Regex.Escape(normalizedLabel);
        string prefix = char.IsLetterOrDigit(normalizedLabel[0]) ? @"(?<![\p{L}\p{N}])" : string.Empty;
        string suffix = char.IsLetterOrDigit(normalizedLabel[^1]) ? @"(?![\p{L}\p{N}])" : string.Empty;
        return Regex.IsMatch(accessibleName, prefix + escaped + suffix, RegexOptions.IgnoreCase);
    }

    private static List<string> GetAllViewXamlPaths()
    {
        string repoRoot = FindRepoRoot();
        var paths = new List<string>
        {
            Path.Combine(repoRoot, "src", "BeamScribe.App", "MainWindow.xaml"),
        };

        string viewsDir = Path.Combine(repoRoot, "src", "BeamScribe.App", "Views");
        paths.AddRange(Directory.GetFiles(viewsDir, "*.xaml", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
        return paths;
    }

    private static XDocument LoadXaml(params string[] relativeSegments) =>
        XDocument.Load(FindRepoFile(relativeSegments));

    private static string FindRepoFile(params string[] relativeSegments)
    {
        string path = Path.Combine(new[] { FindRepoRoot() }.Concat(relativeSegments).ToArray());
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

        throw new DirectoryNotFoundException("Could not locate repository root containing BeamScribe.slnx.");
    }
}
