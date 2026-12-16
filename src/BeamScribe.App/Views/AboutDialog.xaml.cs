using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Navigation;
using System.Windows.Threading;
using BeamScribe.App.Services;

namespace BeamScribe.App.Views;

public partial class AboutDialog : Window
{
    private readonly string _diagnosticInfo;
    private DispatcherTimer? _copyResetTimer;

    public bool CheckForUpdatesRequested { get; private set; }

    public AboutDialog(AboutDialogInfo info, bool canCheckForUpdates)
    {
        InitializeComponent();

        VersionBadgeText.Text = $"v{info.Version}";

        if (info.IsVelopackInstalled)
        {
            InstallStatusDot.Fill = (Brush)FindResource("SuccessBrush");
            InstallStatusText.Text = "Installed via Velopack (auto-updates enabled)";
        }
        else
        {
            InstallStatusDot.Fill = (Brush)FindResource("TextMutedBrush");
            InstallStatusText.Text = "Development / unpacked build";
        }

        string runtimeDesc = $"{RuntimeInformation.FrameworkDescription} ({RuntimeInformation.ProcessArchitecture})";
        string osDesc = RuntimeInformation.OSDescription;

        RuntimeText.Text = runtimeDesc;
        OsText.Text = osDesc;

        if (Uri.TryCreate(info.RepositoryUrl, UriKind.Absolute, out var repoUri))
        {
            RepoLink.NavigateUri = repoUri;
        }
        RepoLinkText.Text = info.RepositoryUrl;

        string licenseUrl = $"{info.RepositoryUrl.TrimEnd('/')}/blob/main/LICENSE";
        if (Uri.TryCreate(licenseUrl, UriKind.Absolute, out var licenseUri))
        {
            LicenseLink.NavigateUri = licenseUri;
        }

        CheckUpdatesButton.Visibility = canCheckForUpdates ? Visibility.Visible : Visibility.Collapsed;

        _diagnosticInfo =
            $"BeamScribe v{info.Version}\n" +
            $"Install: {InstallStatusText.Text}\n" +
            $"Runtime: {runtimeDesc}\n" +
            $"OS: {osDesc}\n" +
            $"Repository: {info.RepositoryUrl}";

        Closed += (_, _) => _copyResetTimer?.Stop();
    }

    private void OnHyperlinkRequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        if (e.Uri is not { IsAbsoluteUri: true } ||
            (e.Uri.Scheme != Uri.UriSchemeHttps && e.Uri.Scheme != Uri.UriSchemeHttp))
        {
            e.Handled = true;
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Could not open link:\n{ex.Message}",
                "Open Link",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        e.Handled = true;
    }

    private void OnCopyInfoClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_diagnosticInfo);
            CopyInfoButton.Content = "Copied!";

            _copyResetTimer?.Stop();
            _copyResetTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1.5)
            };
            _copyResetTimer.Tick += (_, _) =>
            {
                _copyResetTimer?.Stop();
                CopyInfoButton.Content = "Copy Info";
            };
            _copyResetTimer.Start();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Could not copy info to clipboard:\n{ex.Message}",
                "Copy Info",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        CheckForUpdatesRequested = true;
        Close();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
