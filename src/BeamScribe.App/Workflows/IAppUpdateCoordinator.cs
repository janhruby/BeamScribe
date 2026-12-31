namespace BeamScribe.App.Workflows;

public interface IAppUpdateCoordinator
{
    bool IsCheckingForUpdates { get; }
    bool IsDownloadingUpdate { get; }
    bool IsBannerVisible { get; }
    string BannerMessage { get; }
    string BannerActionText { get; }
    string CurrentVersion { get; }
    string RepositoryUrl { get; }
    bool IsInstalled { get; }

    event Action? StateChanged;
    event Action<string>? LogMessage;

    Task CheckForUpdatesAsync(Func<bool> isMachineActive);
    Task CheckForUpdatesInBackgroundAsync(bool enabled);
    Task ApplyBannerUpdateAsync(Func<bool> isMachineActive);
    void DismissBanner();
}
