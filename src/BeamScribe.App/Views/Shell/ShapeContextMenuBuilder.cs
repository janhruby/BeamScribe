using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BeamScribe.App.Controls;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Views.Shell;

internal static class ShapeContextMenuBuilder
{
    public static ContextMenu Build(MainViewModel viewModel, LaserCanvasControl canvas)
    {
        var selected = viewModel.Selection.GetSelectedShapes(viewModel.Document);
        var menu = new ContextMenu { PlacementTarget = canvas };

        if (selected.Count >= 2)
        {
            var alignMenu = new MenuItem { Header = "Align" };
            alignMenu.Items.Add(new MenuItem { Header = "Align Left", Command = viewModel.AlignLeftCommand });
            alignMenu.Items.Add(new MenuItem { Header = "Align Center X", Command = viewModel.AlignCenterXCommand });
            alignMenu.Items.Add(new MenuItem { Header = "Align Right", Command = viewModel.AlignRightCommand });
            alignMenu.Items.Add(new Separator());
            alignMenu.Items.Add(new MenuItem { Header = "Align Top", Command = viewModel.AlignTopCommand });
            alignMenu.Items.Add(new MenuItem { Header = "Align Center Y", Command = viewModel.AlignCenterYCommand });
            alignMenu.Items.Add(new MenuItem { Header = "Align Bottom", Command = viewModel.AlignBottomCommand });
            menu.Items.Add(alignMenu);
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(new MenuItem
        {
            Header = "Group",
            InputGestureText = "Ctrl+G",
            Command = viewModel.GroupSelectedCommand,
            IsEnabled = selected.Count >= 2
        });
        menu.Items.Add(new MenuItem
        {
            Header = "Ungroup",
            InputGestureText = "Ctrl+Shift+G",
            Command = viewModel.UngroupSelectedCommand,
            IsEnabled = selected.OfType<GroupShape>().Any()
        });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem
        {
            Header = "Offset...",
            Command = viewModel.OffsetSelectedCommand
        });
        menu.Items.Add(new Separator());

        var distinctLayerIds = selected
            .SelectMany(s => s.EnumerateLeafShapes())
            .Select(s => s.LayerId)
            .Distinct()
            .ToList();

        var layerMenu = new MenuItem { Header = "Assign to Layer" };
        foreach (var layer in viewModel.Layers.Layers)
        {
            var headerPanel = new StackPanel { Orientation = Orientation.Horizontal };
            headerPanel.Children.Add(new Border
            {
                Width = 12,
                Height = 12,
                CornerRadius = new CornerRadius(2),
                Background = ParseLayerBrush(layer.ColorHex),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            headerPanel.Children.Add(new TextBlock
            {
                Text = layer.Name,
                VerticalAlignment = VerticalAlignment.Center
            });

            var layerId = layer.Id;
            var layerItem = new MenuItem
            {
                Header = headerPanel,
                IsChecked = distinctLayerIds.Count == 1 && distinctLayerIds[0] == layerId
            };
            layerItem.Click += (_, _) => viewModel.Layers.AssignSelectedToLayer(layerId);
            layerMenu.Items.Add(layerItem);
        }

        layerMenu.Items.Add(new Separator());
        var newLayerItem = new MenuItem { Header = "+ New Layer & Assign" };
        newLayerItem.Click += (_, _) => viewModel.Layers.AddLayerAndAssignSelected();
        layerMenu.Items.Add(newLayerItem);

        menu.Items.Add(layerMenu);
        return menu;
    }

    private static SolidColorBrush ParseLayerBrush(string hex)
    {
        try
        {
            if (ColorConverter.ConvertFromString(hex) is Color color)
            {
                return new SolidColorBrush(color);
            }
        }
        catch
        {
            // Fall back to default accent blue if layer color string is invalid
        }
        return new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB));
    }
}
