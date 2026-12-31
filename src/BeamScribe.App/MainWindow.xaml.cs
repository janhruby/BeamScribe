using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BeamScribe.App.Controls;
using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;
using BeamScribe.App.Views.Shell;

namespace BeamScribe.App;

public partial class MainWindow : Window
{
    private readonly ListBoxAutoScroller _consoleAutoScroller;
    private bool _allowClose;
    private bool _isHandlingClose;

    public MainViewModel ViewModel { get; }

    public MainWindow(MainViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InitializeComponent();
        ViewModel = viewModel;
        DataContext = ViewModel;

        TitleBar.MinimizeRequested += (_, _) => WindowState = WindowState.Minimized;
        TitleBar.MaximizeRestoreRequested += (_, _) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        TitleBar.CloseRequested += (_, _) => Close();

        ViewModel.AttachCanvas(CanvasControl);
        CanvasControl.ShapeContextMenuRequested += OnCanvasShapeContextMenuRequested;
        _consoleAutoScroller = MachinePanel.CreateConsoleAutoScroller(ViewModel.Machine);
        ViewModel.TransformBar.ValidationAnnouncementRequested += (_, _) => StatusBar.AnnounceValidationError();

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
        TitleBar.UpdateWindowState(WindowState);
    }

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

    internal static ContextMenu BuildShapeContextMenu(MainViewModel viewModel, LaserCanvasControl canvas) =>
        ShapeContextMenuBuilder.Build(viewModel, canvas);
}
