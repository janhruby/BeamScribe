using System;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BeamScribe.App.Controls;
using BeamScribe.App.ViewModels;

namespace BeamScribe.App;

public partial class MainWindow : Window
{
    public MainViewModel ViewModel { get; }

    public MainWindow()
    {
        InitializeComponent();
        ViewModel = new MainViewModel();
        DataContext = ViewModel;

        ViewModel.AttachCanvas(CanvasControl);
        ViewModel.Machine.ConsoleLines.CollectionChanged += OnConsoleLinesChanged;
        Loaded += async (_, _) => await ViewModel.CheckForUpdatesInBackgroundAsync();
        StateChanged += OnWindowStateChanged;
        Closed += (_, _) => ViewModel.Dispose();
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

    private void OnConsoleLinesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && ConsoleList.Items.Count > 0)
        {
            ConsoleList.ScrollIntoView(ConsoleList.Items[^1]);
        }
    }

    private void OnPositionBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ViewModel.TransformBar.ApplyPositionOrSize(false, false);
    }

    private void OnPositionBoxLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.TransformBar.ApplyPositionOrSize(false, false);

    private void OnWidthBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ViewModel.TransformBar.ApplyPositionOrSize(true, false);
    }

    private void OnWidthBoxLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.TransformBar.ApplyPositionOrSize(true, false);

    private void OnHeightBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ViewModel.TransformBar.ApplyPositionOrSize(false, true);
    }

    private void OnHeightBoxLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.TransformBar.ApplyPositionOrSize(false, true);

    private void OnRotBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ViewModel.TransformBar.ApplyRotation();
    }

    private void OnRotBoxLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.TransformBar.ApplyRotation();

    private void OnCornerBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ViewModel.TransformBar.ApplyCornerRadius();
    }

    private void OnCornerBoxLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.TransformBar.ApplyCornerRadius();

    private void OnLayerControlGotFocus(object sender, RoutedEventArgs e)
        => ViewModel.Layers.BeginLayerEditCheckpoint();

    private void OnLayerPropertyEdited(object sender, SelectionChangedEventArgs e)
        => ViewModel.Layers.CommitLayerEdit();

    private void OnLayerTextLostFocus(object sender, RoutedEventArgs e)
        => ViewModel.Layers.CommitLayerEdit();

    private void OnLayerVisibilityOrOutputChanged(object sender, RoutedEventArgs e)
        => ViewModel.RefreshCanvas();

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

    private void OnExitClick(object sender, RoutedEventArgs e) => Close();
}
