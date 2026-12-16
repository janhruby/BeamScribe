using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Velopack;
using Velopack.Sources;

namespace BeamScribe.App.Services;

public sealed class VelopackUpdateService : IAppUpdateService
{
    public const string DefaultRepositoryUrl = "https://github.com/janhruby/BeamScribe";

    private readonly UpdateManager _updateManager;
    private UpdateInfo? _pendingUpdate;

    public string RepositoryUrl { get; }
    public bool IsInstalled => _updateManager.IsInstalled;
    public string CurrentVersion { get; }

    public VelopackUpdateService(string? repositoryUrl = null)
    {
        RepositoryUrl = string.IsNullOrWhiteSpace(repositoryUrl)
            ? DefaultRepositoryUrl
            : repositoryUrl;

        var source = new GithubSource(RepositoryUrl, accessToken: null, prerelease: false);
        _updateManager = new UpdateManager(source);
        CurrentVersion = ResolveCurrentVersion(_updateManager);
    }

    public async Task<AppUpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        if (!IsInstalled)
        {
            return new AppUpdateCheckResult(AppUpdateStatus.NotInstalled);
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            _pendingUpdate = await _updateManager.CheckForUpdatesAsync().ConfigureAwait(false);
            if (_pendingUpdate == null)
            {
                return new AppUpdateCheckResult(AppUpdateStatus.UpToDate);
            }

            return new AppUpdateCheckResult(
                AppUpdateStatus.UpdateAvailable,
                _pendingUpdate.TargetFullRelease.Version.ToString());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new AppUpdateCheckResult(AppUpdateStatus.Error, ErrorMessage: ex.Message);
        }
    }

    public async Task DownloadAndApplyUpdateAsync(
        Action<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (_pendingUpdate == null)
        {
            throw new InvalidOperationException("No pending update has been checked.");
        }

        await _updateManager.DownloadUpdatesAsync(_pendingUpdate, progress, cancellationToken).ConfigureAwait(false);
        _updateManager.ApplyUpdatesAndRestart(_pendingUpdate);
    }

    private static string ResolveCurrentVersion(UpdateManager updateManager)
    {
        var velopackVersion = updateManager.CurrentVersion?.ToString();
        if (!string.IsNullOrWhiteSpace(velopackVersion))
        {
            return velopackVersion;
        }

        var assembly = typeof(App).Assembly;
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informational))
        {
            return informational.Split('+')[0];
        }

        return assembly.GetName().Version?.ToString(3) ?? "0.1.0";
    }
}
