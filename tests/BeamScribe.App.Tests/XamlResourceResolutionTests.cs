using System.IO;
using System.IO.Packaging;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using System.Xml.Linq;
using BeamScribe.App.Controls;

namespace BeamScribe.App.Tests;

[Collection(WpfStaTestCollection.Name)]
public class XamlResourceResolutionTests
{
    private static readonly XNamespace WpfNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly Regex StaticResourceRegex = new(@"StaticResource\s+([^\}\s,]+)", RegexOptions.Compiled);

    [Theory]
    [InlineData("Colors.xaml", false)]
    [InlineData("FocusVisuals.xaml", false)]
    [InlineData("ValidationAndForms.xaml", false)]
    [InlineData("Buttons.xaml", false)]
    [InlineData("InputsAndControls.xaml", false)]
    [InlineData("ChromeAndPanels.xaml", false)]
    [InlineData("DarkTheme.xaml", true)]
    public void ThemeDictionaries_LoadIndividuallyViaWpfPackUri(string fileName, bool expectMergedOnly)
    {
        RunOnStaThread(() =>
        {
            EnsurePackUriScheme();

            var uri = new Uri($"pack://application:,,,/BeamScribe.App;component/Theme/{fileName}", UriKind.Absolute);
            var dictionary = new ResourceDictionary { Source = uri };

            if (expectMergedOnly)
            {
                Assert.NotEmpty(dictionary.MergedDictionaries);
            }
            else
            {
                Assert.NotEmpty(dictionary.Keys);
            }
        });
    }

    [Fact]
    public void DarkTheme_AllStylesAndControlTemplates_ApplyAndMeasureWithoutResourceErrors()
    {
        RunOnStaThread(() =>
        {
            EnsurePackUriScheme();

            var darkTheme = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/BeamScribe.App;component/Theme/DarkTheme.xaml", UriKind.Absolute)
            };

            var root = new Grid();
            root.Resources.MergedDictionaries.Add(darkTheme);

            var controlsToVerify = new List<FrameworkElement>();

            // FocusVisuals.xaml
            var sharedFocusControl = new Control { Style = (Style)root.FindResource("SharedKeyboardFocusVisualStyle") };
            var insetFocusControl = new Control { Style = (Style)root.FindResource("InsetKeyboardFocusVisualStyle") };
            controlsToVerify.Add(sharedFocusControl);
            controlsToVerify.Add(insetFocusControl);

            // ValidationAndForms.xaml
            var errorTemplateControl = new Control { Template = (ControlTemplate)root.FindResource("AccessibleInputErrorTemplate") };
            var fieldErrorText = new TextBlock { Style = (Style)root.FindResource("FieldErrorTextStyle"), Text = "Invalid value" };
            var formHintText = new TextBlock { Style = (Style)root.FindResource("FormHintTextStyle"), Text = "Helper hint" };
            var errorSummaryBanner = new Border { Style = (Style)root.FindResource("ErrorSummaryBannerStyle") };
            var formFieldLabel = new Label { Style = (Style)root.FindResource("FormFieldLabelStyle"), Content = "Field:" };
            controlsToVerify.AddRange([errorTemplateControl, fieldErrorText, formHintText, errorSummaryBanner, formFieldLabel]);

            // Buttons.xaml
            var compactButton = new Button { Style = (Style)root.FindResource("CompactButtonStyle"), Content = "Compact" };
            var stretchButton = new Button { Style = (Style)root.FindResource("StretchButtonStyle"), Content = "Stretch" };
            var iconButton = new Button { Style = (Style)root.FindResource("IconButtonStyle"), Content = "+" };
            var accentButton = new Button { Style = (Style)root.FindResource("AccentButtonStyle"), Content = "Accent" };
            var dangerButton = new Button { Style = (Style)root.FindResource("DangerButtonStyle"), Content = "Danger" };
            var successInactiveButton = new Button { Style = (Style)root.FindResource("SuccessStateButtonStyle"), Content = "Connect" };
            ButtonAssist.SetIsSuccessActive(successInactiveButton, false);
            var successActiveButton = new Button { Style = (Style)root.FindResource("SuccessStateButtonStyle"), Content = "Disconnect" };
            ButtonAssist.SetIsSuccessActive(successActiveButton, true);
            var compactToggleButton = new ToggleButton { Style = (Style)root.FindResource("CompactToggleButtonStyle"), Content = "Lock" };
            controlsToVerify.AddRange(
            [
                compactButton,
                stretchButton,
                iconButton,
                accentButton,
                dangerButton,
                successInactiveButton,
                successActiveButton,
                compactToggleButton
            ]);

            // InputsAndControls.xaml
            var implicitTextBlock = new TextBlock { Text = "Plain" };
            var implicitCheckBoxUnchecked = new CheckBox { Content = "Unchecked", IsChecked = false };
            var implicitCheckBoxChecked = new CheckBox { Content = "Checked", IsChecked = true };
            var compactTextBox = new TextBox { Style = (Style)root.FindResource("CompactTextBoxStyle"), Text = string.Empty };
            InputAssist.SetPlaceholderText(compactTextBox, "Enter value");
            InputAssist.SetUnitSuffix(compactTextBox, "mm");
            var compactComboBox = new ComboBox { Style = (Style)root.FindResource("CompactComboBoxStyle") };
            var compactListBoxItem = new ListBoxItem { Style = (Style)root.FindResource("CompactListBoxItemStyle"), Content = "Item" };
            var layerFlagCheckBox = new CheckBox { Style = (Style)root.FindResource("LayerFlagCheckBoxStyle"), IsChecked = true };
            controlsToVerify.AddRange(
            [
                implicitTextBlock,
                implicitCheckBoxUnchecked,
                implicitCheckBoxChecked,
                compactTextBox,
                compactComboBox,
                compactListBoxItem,
                layerFlagCheckBox
            ]);

            // ChromeAndPanels.xaml
            var titleBarButton = new Button { Style = (Style)root.FindResource("TitleBarButtonStyle"), Content = "_" };
            var titleBarCloseButton = new Button { Style = (Style)root.FindResource("TitleBarCloseButtonStyle"), Content = "X" };
            var toolStripActionButton = new Button { Style = (Style)root.FindResource("ToolStripActionButtonStyle"), Content = "Action" };
            var chromeMenuItem = new MenuItem { Style = (Style)root.FindResource("ChromeTopMenuItemStyle"), Header = "_File" };
            var chromeMenu = new Menu { Style = (Style)root.FindResource("ChromeMenuStyle") };
            chromeMenu.Items.Add(chromeMenuItem);
            var toolStripRadioUnchecked = new RadioButton { Style = (Style)root.FindResource("ToolStripRadioStyle"), IsChecked = false, Content = "Select" };
            var toolStripRadioChecked = new RadioButton { Style = (Style)root.FindResource("ToolStripRadioStyle"), IsChecked = true, Content = "Line" };
            var panelTabItem = new TabItem { Style = (Style)root.FindResource("PanelTabItemStyle"), Header = "Laser / Job", IsSelected = true, Content = new TextBlock { Text = "Tab body" } };
            var panelTabControl = new TabControl { Style = (Style)root.FindResource("PanelTabControlStyle") };
            panelTabControl.Items.Add(panelTabItem);
            var panelGridSplitter = new GridSplitter { Style = (Style)root.FindResource("PanelGridSplitterStyle") };
            controlsToVerify.AddRange(
            [
                titleBarButton,
                titleBarCloseButton,
                toolStripActionButton,
                chromeMenu,
                chromeMenuItem,
                toolStripRadioUnchecked,
                toolStripRadioChecked,
                panelTabControl,
                panelTabItem,
                panelGridSplitter
            ]);

            foreach (var element in controlsToVerify)
            {
                if (element is MenuItem or TabItem)
                {
                    continue;
                }

                root.Children.Add(element);
            }

            foreach (var element in controlsToVerify)
            {
                if (element is FrameworkElement fe)
                {
                    fe.ApplyTemplate();
                }
            }

            root.Measure(new Size(800, 600));
            root.Arrange(new Rect(0, 0, 800, 600));
            root.UpdateLayout();

            foreach (var control in controlsToVerify.OfType<Control>())
            {
                Assert.True(control.ApplyTemplate() || control.Template is not null, $"Template failed to apply for {control.GetType().Name}.");
            }
        });
    }

    [Fact]
    public void ThemeResourceDictionaries_DeclareMergedDependenciesForAllStaticResources()
    {
        string themeDir = Path.Combine(XamlTestHelper.FindRepoRoot(), "src", "BeamScribe.App", "Theme");
        string[] xamlFiles = Directory.GetFiles(themeDir, "*.xaml", SearchOption.TopDirectoryOnly)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        Assert.NotEmpty(xamlFiles);

        var violations = new List<string>();
        foreach (string filePath in xamlFiles)
        {
            var availableKeys = CollectDefinedKeysWithMergedDependencies(filePath, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            string rawText = File.ReadAllText(filePath);
            string fileName = Path.GetFileName(filePath);

            foreach (Match match in StaticResourceRegex.Matches(rawText))
            {
                string key = match.Groups[1].Value;
                if (key.StartsWith("{x:Type", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!availableKeys.Contains(key))
                {
                    violations.Add($"{fileName} references StaticResource '{key}' without defining or merging its source dictionary.");
                }
            }
        }

        Assert.Empty(violations);
    }

    private static HashSet<string> CollectDefinedKeysWithMergedDependencies(string filePath, HashSet<string> visited)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        string fullPath = Path.GetFullPath(filePath);
        if (!visited.Add(fullPath))
        {
            return keys;
        }

        var doc = XDocument.Load(fullPath);
        var root = doc.Root;
        if (root is null)
        {
            return keys;
        }

        string dir = Path.GetDirectoryName(fullPath)!;
        var merged = root.Element(WpfNs + "ResourceDictionary.MergedDictionaries");
        if (merged is not null)
        {
            foreach (var rd in merged.Elements(WpfNs + "ResourceDictionary"))
            {
                string? source = rd.Attribute("Source")?.Value;
                if (!string.IsNullOrWhiteSpace(source))
                {
                    string childPath = Path.Combine(dir, source.Replace('/', Path.DirectorySeparatorChar));
                    keys.UnionWith(CollectDefinedKeysWithMergedDependencies(childPath, visited));
                }
            }
        }

        foreach (var el in root.Elements())
        {
            if (el.Name == WpfNs + "ResourceDictionary.MergedDictionaries")
            {
                continue;
            }

            string? key = el.Attribute(XamlNs + "Key")?.Value;
            if (!string.IsNullOrWhiteSpace(key))
            {
                keys.Add(key);
            }
        }

        return keys;
    }

    private static void EnsurePackUriScheme()
    {
        if (!UriParser.IsKnownScheme("pack"))
        {
            _ = PackUriHelper.UriSchemePack;
        }
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            throw new AggregateException(failure);
        }
    }
}
