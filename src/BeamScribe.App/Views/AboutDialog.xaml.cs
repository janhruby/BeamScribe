using System.Windows;
using System.Windows.Media;
using System.Windows.Navigation;
using System.Windows.Threading;
using BeamScribe.App.ViewModels;

namespace BeamScribe.App.Views;

public partial class AboutDialog : Window
{
    private readonly AboutDialogViewModel _vm;
    private DispatcherTimer? _copyResetTimer;

    public bool CheckForUpdatesRequested => _vm.CheckForUpdatesRequested;

    public AboutDialog(AboutDialogViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(vm);
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        InstallStatusDot.Fill = vm.IsVelopackInstalled
            ? (Brush)FindResource("SuccessBrush")
            : (Brush)FindResource("TextMutedBrush");

        if (vm.RepoUri is not null)
        {
            RepoLink.NavigateUri = vm.RepoUri;
        }
        if (vm.LicenseUri is not null)
        {
            LicenseLink.NavigateUri = vm.LicenseUri;
        }

        _vm.CopySucceeded += OnCopySucceeded;
        _vm.CloseRequested += Close;
        Closed += (_, _) =>
        {
            _copyResetTimer?.Stop();
            _vm.CopySucceeded -= OnCopySucceeded;
            _vm.CloseRequested -= Close;
        };
    }

    private void OnCopySucceeded()
    {
        _copyResetTimer?.Stop();
        _copyResetTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1.5)
        };
        _copyResetTimer.Tick += (_, _) =>
        {
            _copyResetTimer?.Stop();
            _vm.ResetCopyButtonText();
        };
        _copyResetTimer.Start();
    }

    private void OnHyperlinkRequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        _vm.OpenLink(e.Uri);
        e.Handled = true;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
