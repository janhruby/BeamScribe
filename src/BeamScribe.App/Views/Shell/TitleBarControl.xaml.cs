using System.Windows;
using System.Windows.Controls;

namespace BeamScribe.App.Views.Shell;

public partial class TitleBarControl : UserControl
{
    public event EventHandler? MinimizeRequested;
    public event EventHandler? MaximizeRestoreRequested;
    public event EventHandler? CloseRequested;

    public TitleBarControl()
    {
        InitializeComponent();
    }

    public void UpdateWindowState(WindowState state)
    {
        bool maximized = state == WindowState.Maximized;
        MaxRestoreButton.Content = maximized ? "\uE923" : "\uE922";
        MaxRestoreButton.ToolTip = maximized ? "Restore" : "Maximize";
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => MinimizeRequested?.Invoke(this, EventArgs.Empty);
    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e) => MaximizeRestoreRequested?.Invoke(this, EventArgs.Empty);
    private void OnCloseClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
    private void OnExitClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
}
