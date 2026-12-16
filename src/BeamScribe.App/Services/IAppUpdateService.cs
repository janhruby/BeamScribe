using System;
using System.Threading;
using System.Threading.Tasks;

namespace BeamScribe.App.Services;

public enum AppUpdateStatus
{
    NotInstalled,
    UpToDate,
    UpdateAvailable,
    Error
}

public sealed record AppUpdateCheckResult(
    AppUpdateStatus Status,
    string? TargetVersion = null,
    string? ErrorMessage = null,
    string? ReleaseUrl = null);

public interface IAppUpdateService
{
    string CurrentVersion { get; }
    bool IsInstalled { get; }
    string RepositoryUrl { get; }
    Task<AppUpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default);
    Task DownloadAndApplyUpdateAsync(Action<int>? progress = null, CancellationToken cancellationToken = default);
}
