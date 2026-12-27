using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BeamScribe.App.Controls;
using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Models;

namespace BeamScribe.App;

public partial class MainWindow : Window
{
    private readonly ListBoxAutoScroller _consoleAutoScroller;
    private bool _allowClose;
    private bool _isHandlingClose;

    public MainViewModel ViewModel { get; }

    public MainWindow()
    {
        InitializeComponent();
        ViewModel = new MainViewModel();
        DataContext = ViewModel;

        ViewModel.AttachCanvas(CanvasControl);
        CanvasControl.ShapeContextMenuRequested += OnCanvasShapeContextMenuRequested;
        _consoleAutoScroller = new ListBoxAutoScroller(ConsoleList, ViewModel.Machine.ConsoleLines);
        ViewModel.TransformBar.ValidationAnnouncementRequested += OnTransformValidationAnnouncementRequested;
        Loaded += OnWindowLoaded;
        StateChanged += OnWindowStateChanged;
        Closing += OnWindowClosing;
        Closed += OnWindowClosed;
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnWindowLoaded;
        try
        {
            await ViewModel.InitializeOnStartupAsync();
        }
        catch
        {
            // Never crash startup on background initialization errors
        }
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        bool maximized = WindowState == WindowState.Maximized;
        RootDock.Margin = maximized ? new Thickness(7) : new Thickness(0);
        MaxRestoreButton.Content = maximized ? "\uE923" : "\uE922";
        MaxRestoreButton.ToolTip = maximized ? "Restore" : "Maximize";
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseClick(object sender, RoutedEventArgs e)
        => Close();

    private async void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose || !ViewModel.IsDirty)
        {
            return;
        }

        e.Cancel = true;
        if (_isHandlingClose)
        {
            return;
        }

        _isHandlingClose = true;
        try
        {
            if (await ViewModel.ConfirmCloseAsync())
            {
                _allowClose = true;
                _ = Dispatcher.BeginInvoke(Close);
            }
        }
        finally
        {
            _isHandlingClose = false;
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _consoleAutoScroller.Dispose();
        ViewModel.Dispose();
    }

    private void OnTransformValidationAnnouncementRequested(object? sender, string message)
        => LiveRegionHelper.Announce(TransformValidationSummaryText);

    private void OnPositionBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ViewModel.TransformBar.ApplyPositionOrSize(false, false);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            string prop = ReferenceEquals(sender, NumYBox) ? nameof(TransformBarViewModel.NumY) : nameof(TransformBarViewModel.NumX);
            CancelTransformBoxEdit(sender as TextBox, prop);
            e.Handled = true;
        }
    }

    private void OnPositionBoxLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.TransformBar.ApplyPositionOrSize(false, false);

    private void OnWidthBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ViewModel.TransformBar.ApplyPositionOrSize(true, false);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelTransformBoxEdit(sender as TextBox, nameof(TransformBarViewModel.NumW));
            e.Handled = true;
        }
    }

    private void OnWidthBoxLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.TransformBar.ApplyPositionOrSize(true, false);

    private void OnHeightBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ViewModel.TransformBar.ApplyPositionOrSize(false, true);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelTransformBoxEdit(sender as TextBox, nameof(TransformBarViewModel.NumH));
            e.Handled = true;
        }
    }

    private void OnHeightBoxLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.TransformBar.ApplyPositionOrSize(false, true);

    private void OnRotBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ViewModel.TransformBar.ApplyRotation();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelTransformBoxEdit(sender as TextBox, nameof(TransformBarViewModel.NumRot));
            e.Handled = true;
        }
    }

    private void OnRotBoxLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.TransformBar.ApplyRotation();

    private void OnCornerBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ViewModel.TransformBar.ApplyCornerRadius();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelTransformBoxEdit(sender as TextBox, nameof(TransformBarViewModel.NumCornerRadius));
            e.Handled = true;
        }
    }

    private void OnCornerBoxLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.TransformBar.ApplyCornerRadius();

    private void CancelTransformBoxEdit(TextBox? textBox, string propertyName)
    {
        ViewModel.TransformBar.CancelEdit(propertyName);
        textBox?.SelectAll();
    }

    private void OnLayerControlGotFocus(object sender, RoutedEventArgs e)
        => ViewModel.Layers.BeginLayerEditCheckpoint();

    private void OnLayerPropertyEdited(object sender, SelectionChangedEventArgs e)
        => ViewModel.Layers.CommitLayerEdit();

    private void OnLayerTextLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.Layers.CommitLayerEdit();

    private void OnLayerVisibilityOrOutputChanged(object sender, RoutedEventArgs e)
    {
        ViewModel.MarkDocumentDirty();
        ViewModel.RefreshCanvas();
    }

    private void OnConsoleInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ViewModel.Machine.SendConsoleCommandCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
        {
            ViewModel.Machine.ConsoleHistoryUp();
            ConsoleInputBox.CaretIndex = ConsoleInputBox.Text.Length;
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            ViewModel.Machine.ConsoleHistoryDown();
            ConsoleInputBox.CaretIndex = ConsoleInputBox.Text.Length;
            e.Handled = true;
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return;

        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.Z: ViewModel.UndoCommand.Execute(null); e.Handled = true; return;
                case Key.Y: ViewModel.RedoCommand.Execute(null); e.Handled = true; return;
                case Key.C: ViewModel.CopySelectedCommand.Execute(null); e.Handled = true; return;
                case Key.V: ViewModel.PasteCommand.Execute(null); e.Handled = true; return;
                case Key.D: ViewModel.DuplicateSelectedCommand.Execute(null); e.Handled = true; return;
                case Key.G when shift: ViewModel.UngroupSelectedCommand.Execute(null); e.Handled = true; return;
                case Key.G: ViewModel.GroupSelectedCommand.Execute(null); e.Handled = true; return;
                case Key.N: ViewModel.NewProjectCommand.Execute(null); e.Handled = true; return;
                case Key.O: ViewModel.OpenProjectCommand.Execute(null); e.Handled = true; return;
                case Key.S: ViewModel.SaveProjectCommand.Execute(null); e.Handled = true; return;
                case Key.I: ViewModel.ImportFileCommand.Execute(null); e.Handled = true; return;
            }
        }
        else
        {
            switch (e.Key)
            {
                case Key.Delete: ViewModel.DeleteSelectedCommand.Execute(null); e.Handled = true; return;
                case Key.V: ViewModel.ActiveTool = CanvasTool.Select; e.Handled = true; return;
                case Key.L: ViewModel.ActiveTool = CanvasTool.Line; e.Handled = true; return;
                case Key.R: ViewModel.ActiveTool = CanvasTool.Rectangle; e.Handled = true; return;
                case Key.U: ViewModel.ActiveTool = CanvasTool.RoundedRectangle; e.Handled = true; return;
                case Key.E: ViewModel.ActiveTool = CanvasTool.Ellipse; e.Handled = true; return;
                case Key.T: ViewModel.ActiveTool = CanvasTool.Text; e.Handled = true; return;
                case Key.H: ViewModel.ActiveTool = CanvasTool.Pan; e.Handled = true; return;
                case Key.F: ViewModel.ZoomToFitCommand.Execute(null); e.Handled = true; return;
                case Key.Left: ViewModel.NudgeCommand.Execute("L"); e.Handled = true; return;
                case Key.Right: ViewModel.NudgeCommand.Execute("R"); e.Handled = true; return;
                case Key.Up: ViewModel.NudgeCommand.Execute("U"); e.Handled = true; return;
                case Key.Down: ViewModel.NudgeCommand.Execute("D"); e.Handled = true; return;
            }
        }
    }

    private void OnCanvasShapeContextMenuRequested(LaserCanvasControl canvas)
    {
        var selected = ViewModel.Selection.GetSelectedShapes(ViewModel.Document);
        if (selected.Count == 0) return;

        var menu = BuildShapeContextMenu(ViewModel, canvas);
        canvas.ContextMenu = menu;
        menu.IsOpen = true;
    }

    internal static ContextMenu BuildShapeContextMenu(MainViewModel viewModel, LaserCanvasControl canvas)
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

    private void OnExitClick(object sender, RoutedEventArgs e) => Close();
}
