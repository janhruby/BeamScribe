using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace BeamScribe.App.Tests;

public class XamlTabOrderTests
{
    private static readonly XNamespace WpfNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace ControlsNs = "clr-namespace:BeamScribe.App.Controls";

    [Fact]
    public void MachineSettingsDialog_UsesVisualOrderGridsWithProfilesAndEditorBeforeButtons()
    {
        var doc = LoadXaml("src", "BeamScribe.App", "Views", "MachineSettingsDialog.xaml");
        var root = doc.Root!;

        Assert.Empty(root.Descendants(WpfNs + "DockPanel"));

        var outerGrid = root.Element(WpfNs + "Grid");
        Assert.NotNull(outerGrid);

        var leftGrid = outerGrid!.Elements(WpfNs + "Grid")
            .Single(g => g.Attribute("Grid.Column")?.Value == "0");
        AssertRowHeights(leftGrid, "*", "Auto");

        var profilesList = leftGrid.Elements(WpfNs + "ListBox")
            .Single(lb => lb.Attribute("ItemsSource")?.Value == "{Binding Profiles}");
        var crudGrid = leftGrid.Elements(WpfNs + "Grid").Single();

        Assert.Equal("0", profilesList.Attribute("Grid.Row")?.Value);
        Assert.Equal("1", crudGrid.Attribute("Grid.Row")?.Value);
        AssertElementOrder(leftGrid, profilesList, crudGrid);

        var rightGrid = outerGrid.Elements(WpfNs + "Grid")
            .Single(g => g.Attribute("Grid.Column")?.Value == "2");
        AssertRowHeights(rightGrid, "*", "Auto");

        var editorBorder = rightGrid.Elements(WpfNs + "Border").Single();
        var actionBar = rightGrid.Elements(WpfNs + "StackPanel").Single();

        Assert.Equal("0", editorBorder.Attribute("Grid.Row")?.Value);
        Assert.Equal("1", actionBar.Attribute("Grid.Row")?.Value);
        AssertElementOrder(rightGrid, editorBorder, actionBar);

        var editorGrid = editorBorder.Descendants(WpfNs + "Grid")
            .Single(g => g.Attribute("DataContext")?.Value == "{Binding SelectedProfileEditor}");
        var profileRowInputs = Enumerable.Range(1, 24)
            .Select(row => editorGrid.Elements()
                .Where(e => e.Attribute("Grid.Row")?.Value == row.ToString()
                            && e.Attribute("Grid.Column")?.Value == "1")
                .SelectMany(e => e.DescendantsAndSelf().Where(IsInteractiveInput))
                .FirstOrDefault())
            .Where(e => e is not null)
            .Cast<XElement>()
            .ToList();

        Assert.True(profileRowInputs.Count >= 22);

        var newButton = FindButtonByContent(root, "New");
        var deleteButton = FindButtonByContent(root, "Delete");
        var importButton = FindButtonByContent(root, "Import JSON");
        var exportButton = FindButtonByContent(root, "Export JSON");
        var cancelButton = FindButtonByContent(root, "Cancel");
        var saveButton = FindButtonByContent(root, "Save & Use Profile");

        var orderedSequence = new List<XElement>
        {
            profilesList,
            newButton,
            deleteButton,
            importButton,
            exportButton,
        };
        orderedSequence.AddRange(profileRowInputs);
        orderedSequence.Add(cancelButton);
        orderedSequence.Add(saveButton);

        AssertDocumentOrder(root, orderedSequence);
    }

    [Fact]
    public void PresetsDialog_UsesVisualOrderGridsWithSearchListAndEditorBeforeButtons()
    {
        var doc = LoadXaml("src", "BeamScribe.App", "Views", "PresetsDialog.xaml");
        var root = doc.Root!;

        Assert.Empty(root.Descendants(WpfNs + "DockPanel"));

        var outerGrid = root.Element(WpfNs + "Grid");
        Assert.NotNull(outerGrid);

        var leftGrid = outerGrid!.Elements(WpfNs + "Grid")
            .Single(g => g.Attribute("Grid.Column")?.Value == "0");
        AssertRowHeights(leftGrid, "Auto", "*", "Auto");

        var searchPanel = leftGrid.Elements(WpfNs + "StackPanel")
            .Single(sp => sp.Attribute("Grid.Row")?.Value == "0");
        var searchBox = searchPanel.Elements(WpfNs + "TextBox")
            .Single(tb => (tb.Attribute("Text")?.Value ?? string.Empty).Contains("SearchText", StringComparison.Ordinal));
        var presetsList = leftGrid.Elements(WpfNs + "ListBox")
            .Single(lb => lb.Attribute("ItemsSource")?.Value == "{Binding FilteredPresets}");
        var crudPanel = leftGrid.Elements(WpfNs + "StackPanel")
            .Single(sp => sp.Attribute("Grid.Row")?.Value == "2");

        Assert.Equal("0", searchPanel.Attribute("Grid.Row")?.Value);
        Assert.Equal("1", presetsList.Attribute("Grid.Row")?.Value);
        Assert.Equal("2", crudPanel.Attribute("Grid.Row")?.Value);
        AssertElementOrder(leftGrid, searchPanel, presetsList, crudPanel);

        var rightGrid = outerGrid.Elements(WpfNs + "Grid")
            .Single(g => g.Attribute("Grid.Column")?.Value == "2");
        AssertRowHeights(rightGrid, "*", "Auto");

        var editorBorder = rightGrid.Elements(WpfNs + "Border").Single();
        var actionBar = rightGrid.Elements(WpfNs + "StackPanel").Single();

        Assert.Equal("0", editorBorder.Attribute("Grid.Row")?.Value);
        Assert.Equal("1", actionBar.Attribute("Grid.Row")?.Value);
        AssertElementOrder(rightGrid, editorBorder, actionBar);

        var editorGrid = editorBorder.Descendants(WpfNs + "Grid")
            .Single(g => g.Attribute("DataContext")?.Value == "{Binding SelectedPresetEditor}");
        var presetRowInputs = Enumerable.Range(1, 12)
            .Select(row => editorGrid.Elements()
                .Where(e => e.Attribute("Grid.Row")?.Value == row.ToString()
                            && e.Attribute("Grid.Column")?.Value == "1")
                .SelectMany(e => e.DescendantsAndSelf().Where(IsInteractiveInput))
                .First())
            .ToList();

        Assert.Equal(12, presetRowInputs.Count);

        var newButton = FindButtonByContent(root, "New");
        var duplicateButton = FindButtonByContent(root, "Duplicate");
        var deleteButton = FindButtonByContent(root, "Delete");
        var importButton = FindButtonByContent(root, "Import JSON");
        var exportButton = FindButtonByContent(root, "Export JSON");
        var applyButton = FindButtonByContent(root, "Apply to Active Layer");
        var saveCloseButton = FindButtonByContent(root, "Save & Close");

        var orderedSequence = new List<XElement>
        {
            searchBox,
            presetsList,
            newButton,
            duplicateButton,
            deleteButton,
            importButton,
            exportButton,
        };
        orderedSequence.AddRange(presetRowInputs);
        orderedSequence.Add(applyButton);
        orderedSequence.Add(saveCloseButton);

        AssertDocumentOrder(root, orderedSequence);
    }

    [Fact]
    public void MainWindow_RootDockIsGridInVisualOrderWithCanvasBeforeRightDock()
    {
        var doc = LoadXaml("src", "BeamScribe.App", "MainWindow.xaml");
        var root = doc.Root!;

        Assert.Empty(root.Descendants(WpfNs + "DockPanel"));

        var rootDock = root.Elements(WpfNs + "Grid")
            .Single(g => g.Attribute(XamlNs + "Name")?.Value == "RootDock");

        AssertRowHeights(rootDock, "Auto", "Auto", "Auto", "*", "Auto");
        AssertColumnWidths(rootDock, "Auto", "*", "Auto");

        var directChildren = rootDock.Elements()
            .Where(e => e.Name != WpfNs + "Grid.RowDefinitions" && e.Name != WpfNs + "Grid.ColumnDefinitions")
            .ToList();

        Assert.Equal(7, directChildren.Count);

        var titleBar = directChildren[0];
        var topToolbar = directChildren[1];
        var updateBanner = directChildren[2];
        var leftToolstrip = directChildren[3];
        var canvasControl = directChildren[4];
        var rightDock = directChildren[5];
        var statusBar = directChildren[6];

        Assert.Equal("0", titleBar.Attribute("Grid.Row")?.Value);
        Assert.Equal("3", titleBar.Attribute("Grid.ColumnSpan")?.Value);

        Assert.Equal("1", topToolbar.Attribute("Grid.Row")?.Value);
        Assert.Equal("3", topToolbar.Attribute("Grid.ColumnSpan")?.Value);

        Assert.Equal("2", updateBanner.Attribute("Grid.Row")?.Value);
        Assert.Equal("3", updateBanner.Attribute("Grid.ColumnSpan")?.Value);

        Assert.Equal("3", leftToolstrip.Attribute("Grid.Row")?.Value);
        Assert.Equal("0", leftToolstrip.Attribute("Grid.Column")?.Value);

        Assert.Equal(ControlsNs + "LaserCanvasControl", canvasControl.Name);
        Assert.Equal("CanvasControl", canvasControl.Attribute(XamlNs + "Name")?.Value);
        Assert.Equal("3", canvasControl.Attribute("Grid.Row")?.Value);
        Assert.Equal("1", canvasControl.Attribute("Grid.Column")?.Value);

        Assert.Equal(WpfNs + "Grid", rightDock.Name);
        Assert.Equal("3", rightDock.Attribute("Grid.Row")?.Value);
        Assert.Equal("2", rightDock.Attribute("Grid.Column")?.Value);

        Assert.Equal("4", statusBar.Attribute("Grid.Row")?.Value);
        Assert.Equal("3", statusBar.Attribute("Grid.ColumnSpan")?.Value);

        AssertDocumentOrder(root, [leftToolstrip, canvasControl, rightDock, statusBar]);
    }

    [Fact]
    public void MainWindow_CutsLayersAndConsolePanels_DeclareControlsInVisualOrder()
    {
        var doc = LoadXaml("src", "BeamScribe.App", "MainWindow.xaml");
        var root = doc.Root!;

        var layersList = root.Descendants(WpfNs + "ListBox")
            .Single(lb => lb.Attribute("ItemsSource")?.Value == "{Binding Layers.Layers}");
        var layersPanel = layersList.Parent!;

        Assert.Equal(WpfNs + "Grid", layersPanel.Name);
        AssertRowHeights(layersPanel, "Auto", "Auto", "*", "Auto");

        var layersChildren = layersPanel.Elements()
            .Where(e => e.Name != WpfNs + "Grid.RowDefinitions")
            .ToList();
        Assert.Equal(4, layersChildren.Count);

        var headerGrid = layersChildren[0];
        var columnLabelsGrid = layersChildren[1];
        var listBoxChild = layersChildren[2];
        var selectedLayerBorder = layersChildren[3];

        Assert.Equal("0", headerGrid.Attribute("Grid.Row")?.Value);
        Assert.Equal("1", columnLabelsGrid.Attribute("Grid.Row")?.Value);
        Assert.Equal("2", listBoxChild.Attribute("Grid.Row")?.Value);
        Assert.Equal("3", selectedLayerBorder.Attribute("Grid.Row")?.Value);

        Assert.Same(layersList, listBoxChild);
        Assert.Contains(
            selectedLayerBorder.Descendants(WpfNs + "StackPanel"),
            sp => sp.Attribute("DataContext")?.Value == "{Binding Layers.SelectedLayer}");
        AssertElementOrder(layersPanel, headerGrid, columnLabelsGrid, layersList, selectedLayerBorder);

        var consoleTab = root.Descendants(WpfNs + "TabItem")
            .Single(ti => ti.Attribute("Header")?.Value == "Console");
        var consoleGrid = consoleTab.Element(WpfNs + "Grid");
        Assert.NotNull(consoleGrid);
        AssertRowHeights(consoleGrid!, "*", "Auto");

        var consoleList = consoleGrid!.Elements(WpfNs + "ListBox")
            .Single(lb => lb.Attribute(XamlNs + "Name")?.Value == "ConsoleList");
        var commandBarGrid = consoleGrid.Elements(WpfNs + "Grid").Single();

        Assert.Equal("0", consoleList.Attribute("Grid.Row")?.Value);
        Assert.Equal("1", commandBarGrid.Attribute("Grid.Row")?.Value);
        AssertColumnWidths(commandBarGrid, "Auto", "*", "Auto");

        var commandLabel = commandBarGrid.Elements(WpfNs + "Label")
            .Single(l => l.Attribute("Target")?.Value == "{Binding ElementName=ConsoleInputBox}");
        var consoleInput = commandBarGrid.Elements(WpfNs + "TextBox")
            .Single(tb => tb.Attribute(XamlNs + "Name")?.Value == "ConsoleInputBox");
        var sendButton = commandBarGrid.Elements(WpfNs + "Button")
            .Single(b => b.Attribute("Content")?.Value == "Send");

        Assert.Equal("0", commandLabel.Attribute("Grid.Column")?.Value);
        Assert.Equal("1", consoleInput.Attribute("Grid.Column")?.Value);
        Assert.Equal("2", sendButton.Attribute("Grid.Column")?.Value);
        AssertElementOrder(commandBarGrid, commandLabel, consoleInput, sendButton);

        AssertDocumentOrder(root, [layersList, selectedLayerBorder, consoleList, commandLabel, consoleInput, sendButton]);
    }

    [Fact]
    public void TitleBarButtonStyles_ExcludeCaptionButtonsFromTabOrderWithoutClearingFocusVisual()
    {
        var themeDoc = LoadXaml("src", "BeamScribe.App", "Theme", "DarkTheme.xaml");
        var themeRoot = themeDoc.Root!;

        var titleBarStyle = themeRoot.Elements(WpfNs + "Style")
            .Single(s => s.Attribute(XamlNs + "Key")?.Value == "TitleBarButtonStyle");
        var isTabStopSetter = titleBarStyle.Elements(WpfNs + "Setter")
            .SingleOrDefault(s => s.Attribute("Property")?.Value == "IsTabStop");
        Assert.NotNull(isTabStopSetter);
        Assert.Equal("False", isTabStopSetter!.Attribute("Value")?.Value);

        var focusVisualSetter = titleBarStyle.Elements(WpfNs + "Setter")
            .SingleOrDefault(s => s.Attribute("Property")?.Value == "FocusVisualStyle");
        Assert.NotNull(focusVisualSetter);
        Assert.Equal("{StaticResource InsetKeyboardFocusVisualStyle}", focusVisualSetter!.Attribute("Value")?.Value);

        var closeButtonStyle = themeRoot.Elements(WpfNs + "Style")
            .Single(s => s.Attribute(XamlNs + "Key")?.Value == "TitleBarCloseButtonStyle");
        Assert.Equal("{StaticResource TitleBarButtonStyle}", closeButtonStyle.Attribute("BasedOn")?.Value);
        Assert.DoesNotContain(
            closeButtonStyle.Elements(WpfNs + "Setter"),
            s => s.Attribute("Property")?.Value == "IsTabStop");

        var mainWindowDoc = LoadXaml("src", "BeamScribe.App", "MainWindow.xaml");
        var captionButtons = mainWindowDoc.Descendants(WpfNs + "Button")
            .Where(b => b.Attribute("ToolTip")?.Value is "Minimize" or "Maximize" or "Close")
            .ToList();

        Assert.Equal(3, captionButtons.Count);
        Assert.All(captionButtons, button =>
        {
            Assert.Null(button.Attribute("IsTabStop"));
            var style = button.Attribute("Style")?.Value;
            Assert.True(style is "{StaticResource TitleBarButtonStyle}" or "{StaticResource TitleBarCloseButtonStyle}");
        });
    }

    private static bool IsInteractiveInput(XElement element) =>
        element.Name == WpfNs + "TextBox"
        || element.Name == WpfNs + "ComboBox"
        || element.Name == WpfNs + "CheckBox";

    private static XElement FindButtonByContent(XElement root, string content) =>
        root.Descendants(WpfNs + "Button")
            .Single(b => b.Attribute("Content")?.Value == content);

    private static void AssertRowHeights(XElement grid, params string[] expectedHeights)
    {
        var heights = grid.Element(WpfNs + "Grid.RowDefinitions")?
            .Elements(WpfNs + "RowDefinition")
            .Select(r => r.Attribute("Height")?.Value ?? string.Empty)
            .ToArray();

        Assert.Equal(expectedHeights, heights);
    }

    private static void AssertColumnWidths(XElement grid, params string[] expectedWidths)
    {
        var widths = grid.Element(WpfNs + "Grid.ColumnDefinitions")?
            .Elements(WpfNs + "ColumnDefinition")
            .Select(c => c.Attribute("Width")?.Value ?? string.Empty)
            .ToArray();

        Assert.Equal(expectedWidths, widths);
    }

    private static void AssertElementOrder(XElement parent, params XElement[] expectedOrder)
    {
        var children = parent.Elements().ToList();
        var indices = expectedOrder.Select(e => children.IndexOf(e)).ToArray();

        Assert.All(indices, index => Assert.True(index >= 0));
        for (int i = 1; i < indices.Length; i++)
        {
            Assert.True(indices[i - 1] < indices[i], $"Expected element at position {i - 1} before position {i}.");
        }
    }

    private static void AssertDocumentOrder(XElement root, IReadOnlyList<XElement> expectedOrder)
    {
        var allElements = root.DescendantsAndSelf().ToList();
        var indices = expectedOrder.Select(e => allElements.IndexOf(e)).ToArray();

        Assert.All(indices, index => Assert.True(index >= 0));
        for (int i = 1; i < indices.Length; i++)
        {
            Assert.True(
                indices[i - 1] < indices[i],
                $"Expected {expectedOrder[i - 1].Name.LocalName} (index {indices[i - 1]}) before {expectedOrder[i].Name.LocalName} (index {indices[i]}).");
        }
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
}
