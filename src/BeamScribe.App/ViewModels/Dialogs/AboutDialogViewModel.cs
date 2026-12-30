using System.Runtime.InteropServices;
using BeamScribe.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeamScribe.App.ViewModels;

public sealed partial class AboutDialogViewModel : ObservableObject
{
    private readonly IClipboardService _clipboard;
    private readonly IExternalProcessLauncher _launcher;
    private readonly IUserPromptService _prompts;

    public string VersionBadgeText { get; }
    public bool IsVelopackInstalled { get; }
    public string InstallStatusText { get; }
    public string RuntimeText { get; }
    public string OsText { get; }
    public string RepositoryUrl { get; }
    public Uri? RepoUri { get; }
    public Uri? LicenseUri { get; }
    public bool CanCheckForUpdates { get; }
    public string DiagnosticInfo { get; }

    [ObservableProperty] public partial string CopyButtonText { get; set; } = "Copy Info";
    public bool CheckForUpdatesRequested { get; private set; }

    public event Action? CopySucceeded;
    public event Action? CloseRequested;

    public AboutDialogViewModel(
        AboutDialogInfo info,
        bool canCheckForUpdates,
        IClipboardService clipboard,
        IExternalProcessLauncher launcher,
        IUserPromptService prompts)
    {
        ArgumentNullException.ThrowIfNull(info);
        _clipboard = clipboard;
        _launcher = launcher;
        _prompts = prompts;

        VersionBadgeText = $"v{info.Version}";
        IsVelopackInstalled = info.IsVelopackInstalled;
        InstallStatusText = info.IsVelopackInstalled
            ? "Installed via Velopack (auto-updates enabled)"
            : "Development / unpacked build";
        RuntimeText = $"{RuntimeInformation.FrameworkDescription} ({RuntimeInformation.ProcessArchitecture})";
        OsText = RuntimeInformation.OSDescription;
        RepositoryUrl = info.RepositoryUrl;
        RepoUri = Uri.TryCreate(info.RepositoryUrl, UriKind.Absolute, out var repoUri) ? repoUri : null;
        LicenseUri = Uri.TryCreate($"{info.RepositoryUrl.TrimEnd('/')}/blob/main/LICENSE", UriKind.Absolute, out var licenseUri) ? licenseUri : null;
        CanCheckForUpdates = canCheckForUpdates;

        DiagnosticInfo =
            $"BeamScribe v{info.Version}\n" +
            $"Install: {InstallStatusText}\n" +
            $"Runtime: {RuntimeText}\n" +
            $"OS: {OsText}\n" +
            $"Repository: {info.RepositoryUrl}";
    }

    public void OpenLink(Uri? uri)
    {
        if (uri is not { IsAbsoluteUri: true } ||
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
            _prompts.ShowError($"Could not open link:\n{ex.Message}", "Open Link");
        }
    }

    [RelayCommand]
    private void CopyInfo()
    {
        try
        {
            _clipboard.SetText(DiagnosticInfo);
            CopyButtonText = "Copied!";
            CopySucceeded?.Invoke();
        }
        catch (Exception ex)
        {
            _prompts.ShowError($"Could not copy info to clipboard:\n{ex.Message}", "Copy Info");
        }
    }

    [RelayCommand]
    private void CheckUpdates()
    {
        CheckForUpdatesRequested = true;
        CloseRequested?.Invoke();
    }

    public void ResetCopyButtonText() => CopyButtonText = "Copy Info";
}
