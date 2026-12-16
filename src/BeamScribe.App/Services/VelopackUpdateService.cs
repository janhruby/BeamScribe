using System;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BeamScribe.Core.Versioning;
using Velopack;
using Velopack.Sources;

namespace BeamScribe.App.Services;

public sealed class VelopackUpdateService : IAppUpdateService
{
    public const string DefaultRepositoryUrl = "https://github.com/janhruby/BeamScribe";

    private static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(8)
    };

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
            return await CheckLatestGitHubReleaseAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            _pendingUpdate = await _updateManager.CheckForUpdatesAsync().ConfigureAwait(false);
            if (_pendingUpdate == null)
            {
                return new AppUpdateCheckResult(AppUpdateStatus.UpToDate);
            }

            string target = _pendingUpdate.TargetFullRelease.Version.ToString();
            string releaseUrl = $"{RepositoryUrl.TrimEnd('/')}/releases/tag/v{target}";
            return new AppUpdateCheckResult(
                AppUpdateStatus.UpdateAvailable,
                target,
                ReleaseUrl: releaseUrl);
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

    private async Task<AppUpdateCheckResult> CheckLatestGitHubReleaseAsync(CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(RepositoryUrl, UriKind.Absolute, out var repoUri) ||
            !string.Equals(repoUri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            return new AppUpdateCheckResult(AppUpdateStatus.NotInstalled);
        }

        var segments = repoUri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
        {
            return new AppUpdateCheckResult(AppUpdateStatus.NotInstalled);
        }

        string owner = segments[0];
        string repo = segments[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase)
            ? segments[1][..^4]
            : segments[1];
        string apiUrl = $"https://api.github.com/repos/{owner}/{repo}/releases/latest";

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, apiUrl);
            string uaVersion = AppVersionComparer.Normalize(CurrentVersion);
            request.Headers.TryAddWithoutValidation(
                "User-Agent",
                string.IsNullOrEmpty(uaVersion) ? "BeamScribe" : $"BeamScribe/{uaVersion}");
            request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");

            using var response = await SharedHttpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new AppUpdateCheckResult(AppUpdateStatus.UpToDate);
            }

            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;

            bool isDraft = root.TryGetProperty("draft", out var draftProp) && draftProp.ValueKind == JsonValueKind.True;
            bool isPrerelease = root.TryGetProperty("prerelease", out var preProp) && preProp.ValueKind == JsonValueKind.True;
            string? tagName = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() : null;
            string? htmlUrl = root.TryGetProperty("html_url", out var urlProp) ? urlProp.GetString() : null;

            if (isDraft || isPrerelease || string.IsNullOrWhiteSpace(tagName))
            {
                return new AppUpdateCheckResult(AppUpdateStatus.UpToDate);
            }

            string target = AppVersionComparer.Normalize(tagName);
            if (AppVersionComparer.IsNewerVersion(CurrentVersion, target))
            {
                string releaseUrl = !string.IsNullOrWhiteSpace(htmlUrl)
                    ? htmlUrl
                    : $"{RepositoryUrl.TrimEnd('/')}/releases/latest";
                return new AppUpdateCheckResult(
                    AppUpdateStatus.UpdateAvailable,
                    target,
                    ReleaseUrl: releaseUrl);
            }

            return new AppUpdateCheckResult(AppUpdateStatus.UpToDate);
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
