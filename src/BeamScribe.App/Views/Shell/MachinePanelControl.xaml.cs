using System.Windows.Controls;
using System.Windows.Input;
using BeamScribe.App.Controls;
using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;

namespace BeamScribe.App.Views.Shell;

public partial class MachinePanelControl : UserControl
{
    private MainViewModel? ViewModel => DataContext as MainViewModel;

    public MachinePanelControl()
    {
        InitializeComponent();
    }

    internal ListBoxAutoScroller CreateConsoleAutoScroller(MachineControlViewModel machine) =>
        new(ConsoleList, machine.ConsoleLines);

    private void OnConsoleInputKeyDown(object sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm) return;

        if (e.Key == Key.Enter)
        {
            vm.Machine.SendConsoleCommandCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
        {
            vm.Machine.ConsoleHistoryUp();
            ConsoleInputBox.CaretIndex = ConsoleInputBox.Text.Length;
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            vm.Machine.ConsoleHistoryDown();
            ConsoleInputBox.CaretIndex = ConsoleInputBox.Text.Length;
            e.Handled = true;
        }
    }
}
