using BeamScribe.App.Services;

namespace BeamScribe.App.Workflows;

public sealed class AppUpdateCoordinator : IAppUpdateCoordinator
{
    private readonly IAppUpdateService _updateService;
    private readonly IUserPromptService _prompts;
    private readonly IExternalProcessLauncher _launcher;
    private readonly IUiDispatcher _dispatcher;

    private string? _availableUpdateVersion;
    private string? _availableReleaseUrl;

    public bool IsCheckingForUpdates { get; private set; }
    public bool IsDownloadingUpdate { get; private set; }
    public bool IsBannerVisible { get; private set; }
    public string BannerMessage { get; private set; } = string.Empty;
    public string BannerActionText { get; private set; } = string.Empty;
    public string CurrentVersion => _updateService.CurrentVersion;
    public string RepositoryUrl => _updateService.RepositoryUrl;
    public bool IsInstalled => _updateService.IsInstalled;

    public event Action? StateChanged;
    public event Action<string>? LogMessage;

    public AppUpdateCoordinator(
        IAppUpdateService updateService,
        IUserPromptService prompts,
        IExternalProcessLauncher launcher,
        IUiDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(updateService);
        ArgumentNullException.ThrowIfNull(prompts);
        ArgumentNullException.ThrowIfNull(launcher);
        ArgumentNullException.ThrowIfNull(dispatcher);

        _updateService = updateService;
        _prompts = prompts;
        _launcher = launcher;
        _dispatcher = dispatcher;
    }

    public async Task CheckForUpdatesAsync(Func<bool> isMachineActive)
    {
        if (IsCheckingForUpdates || IsDownloadingUpdate) return;
        IsCheckingForUpdates = true;
        StateChanged?.Invoke();
        try
        {
            var result = await _updateService.CheckForUpdatesAsync();
            switch (result.Status)
            {
                case AppUpdateStatus.NotInstalled:
                    _prompts.ShowInfo(
                        $"BeamScribe v{_updateService.CurrentVersion} is running in development/uninstalled mode.\n\nAutomatic updates are available when installed via the Velopack Windows installer.",
                        "Updates Unavailable");
                    break;

                case AppUpdateStatus.UpToDate:
                    _prompts.ShowInfo(
                        $"BeamScribe v{_updateService.CurrentVersion} is up to date.",
                        "No Updates Available");
                    break;

                case AppUpdateStatus.Error:
                    LogMessage?.Invoke($"[WARN] Update check failed: {result.ErrorMessage}");
                    _prompts.ShowError(
                        $"Unable to check for updates:\n{result.ErrorMessage}",
                        "Update Check Failed");
                    break;

                case AppUpdateStatus.UpdateAvailable:
                    if (!string.IsNullOrWhiteSpace(result.TargetVersion))
                    {
                        ShowBanner(result.TargetVersion, result.ReleaseUrl);
                    }
                    await ApplyAvailableUpdateAsync(result.TargetVersion, result.ReleaseUrl, confirmBeforeAction: true, isMachineActive);
                    break;
            }
        }
        finally
        {
            IsCheckingForUpdates = false;
            StateChanged?.Invoke();
        }
    }

    public async Task CheckForUpdatesInBackgroundAsync(bool enabled)
    {
        if (!enabled || IsCheckingForUpdates || IsDownloadingUpdate) return;

        IsCheckingForUpdates = true;
        StateChanged?.Invoke();
        try
        {
            var result = await _updateService.CheckForUpdatesAsync();
            if (result.Status == AppUpdateStatus.UpdateAvailable &&
                !string.IsNullOrWhiteSpace(result.TargetVersion))
            {
                ShowBanner(result.TargetVersion, result.ReleaseUrl);
                LogMessage?.Invoke($"[INFO] Update available: BeamScribe v{result.TargetVersion}");
            }
        }
        catch
        {
            // Startup check should fail silently when offline or unreachable
        }
        finally
        {
            IsCheckingForUpdates = false;
            StateChanged?.Invoke();
        }
    }

    public Task ApplyBannerUpdateAsync(Func<bool> isMachineActive) =>
        IsDownloadingUpdate
            ? Task.CompletedTask
            : ApplyAvailableUpdateAsync(_availableUpdateVersion, _availableReleaseUrl, confirmBeforeAction: false, isMachineActive);

    public void DismissBanner()
    {
        IsBannerVisible = false;
        StateChanged?.Invoke();
    }

    private void ShowBanner(string targetVersion, string? releaseUrl)
    {
        _availableUpdateVersion = targetVersion;
        _availableReleaseUrl = releaseUrl;
        BannerMessage = $"BeamScribe v{targetVersion} is available (current: v{_updateService.CurrentVersion}).";
        BannerActionText = _updateService.IsInstalled ? "Update & Restart" : "Download Release";
        IsBannerVisible = true;
        StateChanged?.Invoke();
    }

    private async Task ApplyAvailableUpdateAsync(string? targetVersion, string? releaseUrl, bool confirmBeforeAction, Func<bool> isMachineActive)
    {
        if (_updateService.IsInstalled)
        {
            if (isMachineActive())
            {
                _prompts.ShowInfo(
                    $"BeamScribe v{targetVersion} is available.\n\nPlease stop the active laser job before installing the update.",
                    "Update Available");
                return;
            }

            if (confirmBeforeAction && !_prompts.ConfirmInfo(
                    $"BeamScribe v{targetVersion} is available (current: v{_updateService.CurrentVersion}).\n\nDownload and restart BeamScribe now to install?",
                    "Update Available"))
            {
                return;
            }

            await DownloadAndInstallUpdateAsync(targetVersion);
            return;
        }

        if (confirmBeforeAction && !_prompts.ConfirmInfo(
                $"BeamScribe v{targetVersion} is available (current: v{_updateService.CurrentVersion}).\n\nOpen the GitHub Releases page to download it?",
                "Update Available"))
        {
            return;
        }

        OpenExternalUrl(releaseUrl ?? $"{_updateService.RepositoryUrl.TrimEnd('/')}/releases/latest");
    }

    private async Task DownloadAndInstallUpdateAsync(string? targetVersion)
    {
        IsDownloadingUpdate = true;
        BannerActionText = "Downloading...";
        StateChanged?.Invoke();
        LogMessage?.Invoke($"[INFO] Downloading BeamScribe v{targetVersion}...");
        try
        {
            await _updateService.DownloadAndApplyUpdateAsync(pct =>
                _dispatcher.BeginInvoke(() =>
                {
                    BannerActionText = $"Downloading {pct}%...";
                    StateChanged?.Invoke();
                }));
        }
        catch (Exception ex)
        {
            BannerActionText = "Update & Restart";
            LogMessage?.Invoke($"[WARN] Update download/install failed: {ex.Message}");
            _prompts.ShowError($"Failed to download or install update:\n{ex.Message}", "Update Failed");
        }
        finally
        {
            IsDownloadingUpdate = false;
            StateChanged?.Invoke();
        }
    }

    private void OpenExternalUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return;
        }

        try
        {
            _launcher.OpenUri(uri);
        }
        catch (Exception ex)
        {
            LogMessage?.Invoke($"[WARN] Could not open release page: {ex.Message}");
            _prompts.ShowError($"Could not open link:\n{ex.Message}", "Open Link");
        }
    }
}
