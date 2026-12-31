using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;

using BeamScribe.App.Tests.TestFakes;

namespace BeamScribe.App.Tests;

public class MainViewModelUpdateTests
{
    private sealed class RecordingDialogService : IDialogService
    {
        public bool ConfirmInfoResult { get; set; } = true;
        public List<(string Message, string Title)> InfoDialogs { get; } = [];
        public List<(string Message, string Title)> ConfirmInfoDialogs { get; } = [];
        public List<(string Message, string Title)> ErrorDialogs { get; } = [];

        public void ShowInfo(string message, string title) => InfoDialogs.Add((message, title));

        public void ShowError(string message, string title) => ErrorDialogs.Add((message, title));

        public bool ConfirmInfo(string message, string title)
        {
            ConfirmInfoDialogs.Add((message, title));
            return ConfirmInfoResult;
        }

        public bool ConfirmWarning(string message, string title) => true;
        public UnsavedChangesChoice ConfirmUnsavedChanges(string documentName, string actionDescription) => UnsavedChangesChoice.DontSave;
        public CustomGCodeImportChoice ConfirmImportedCustomGCode(IReadOnlyList<ImportedProfileCustomGCode> profilesWithCustomGCode) => CustomGCodeImportChoice.AcceptCustomGCode;
        public bool ShowPreBurnConfirmation(PreBurnSummary summary) => true;
        public string? OpenFile(string filter) => null;
        public string? SaveFile(string filter, string defaultExt, string fileName) => null;
        public TextDialogResult? ShowTextDialog() => null;
        public GridArrayDialogResult? ShowGridArrayDialog() => null;
        public OffsetDialogResult? ShowOffsetDialog() => null;
        public void ShowPresetsDialog(LaserLayer? targetLayer, Action onApplied, Action? onBeforeApply = null) { }
        public MachineProfile? ShowMachineSettingsDialog(Guid? activeProfileId) => null;
        public void ShowGCodePreview(ToolpathJob job, MachineProfile machine, IEnumerable<LaserLayer> layers, IReadOnlyList<string> gcode) { }
        public bool ShowImportValidationDialog(string fileName, ImportResult result) => true;
        public void ShowAboutDialog(AboutDialogInfo info, Action? onCheckForUpdates = null) { }
    }

    private sealed class FakeUpdateService : IAppUpdateService
    {
        public string CurrentVersion { get; set; } = "1.0.0";
        public bool IsInstalled { get; set; } = true;
        public string RepositoryUrl { get; set; } = "https://github.com/janhruby/BeamScribe/";
        public AppUpdateCheckResult CheckResult { get; set; } = new(AppUpdateStatus.UpToDate);
        public int CheckCalls { get; private set; }
        public int DownloadAndApplyCalls { get; private set; }

        public Task<AppUpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
        {
            CheckCalls++;
            return Task.FromResult(CheckResult);
        }

        public Task DownloadAndApplyUpdateAsync(Action<int>? progress = null, CancellationToken cancellationToken = default)
        {
            DownloadAndApplyCalls++;
            return Task.CompletedTask;
        }
    }

    private static string CreateTempDirectory()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"BeamScribe_UpdateTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task CheckForUpdatesCommand_InstalledAndLaserActive_ShowsSafetyWarningWithoutConfirmOrDownload(
        bool isJobRunning,
        bool isLaserFiring)
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var dialogs = new RecordingDialogService { ConfirmInfoResult = true };
            var updateService = new FakeUpdateService
            {
                IsInstalled = true,
                CheckResult = new AppUpdateCheckResult(AppUpdateStatus.UpdateAvailable, TargetVersion: "2.0.0")
            };
            var openedUris = new List<Uri>();

            using var vm = MainViewModelTestHarness.CreateMainViewModel(
                dialogs,
                new JsonStore(tempDir),
                updateService,
                generateToolpath: null,
                openExternalUri: openedUris.Add);

            vm.Machine.IsJobRunning = isJobRunning;
            vm.Machine.IsLaserFiring = isLaserFiring;

            await vm.CheckForUpdatesCommand.ExecuteAsync(null);

            var info = Assert.Single(dialogs.InfoDialogs);
            Assert.Equal("Update Available", info.Title);
            Assert.Contains("BeamScribe v2.0.0 is available.", info.Message);
            Assert.Contains("Please stop the active laser job before installing the update.", info.Message);
            Assert.Empty(dialogs.ConfirmInfoDialogs);
            Assert.Equal(0, updateService.DownloadAndApplyCalls);
            Assert.Empty(openedUris);
            Assert.True(vm.IsUpdateBannerVisible);
            Assert.False(vm.IsCheckingForUpdates);
            Assert.False(vm.IsDownloadingUpdate);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task CheckForUpdatesCommand_InstalledAndConfirmed_DownloadsAndInstallsUpdate()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var dialogs = new RecordingDialogService { ConfirmInfoResult = true };
            var updateService = new FakeUpdateService
            {
                CurrentVersion = "1.0.0",
                IsInstalled = true,
                CheckResult = new AppUpdateCheckResult(AppUpdateStatus.UpdateAvailable, TargetVersion: "2.1.0")
            };

            using var vm = MainViewModelTestHarness.CreateMainViewModel(
                dialogs,
                new JsonStore(tempDir),
                updateService,
                generateToolpath: null,
                openExternalUri: _ => { });

            await vm.CheckForUpdatesCommand.ExecuteAsync(null);

            var confirm = Assert.Single(dialogs.ConfirmInfoDialogs);
            Assert.Equal("Update Available", confirm.Title);
            Assert.Contains("BeamScribe v2.1.0 is available (current: v1.0.0).", confirm.Message);
            Assert.Empty(dialogs.InfoDialogs);
            Assert.Equal(1, updateService.DownloadAndApplyCalls);
            Assert.False(vm.IsCheckingForUpdates);
            Assert.False(vm.IsDownloadingUpdate);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task CheckForUpdatesCommand_InstalledAndDeclined_DoesNotDownloadUpdate()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var dialogs = new RecordingDialogService { ConfirmInfoResult = false };
            var updateService = new FakeUpdateService
            {
                IsInstalled = true,
                CheckResult = new AppUpdateCheckResult(AppUpdateStatus.UpdateAvailable, TargetVersion: "2.1.0")
            };

            using var vm = MainViewModelTestHarness.CreateMainViewModel(
                dialogs,
                new JsonStore(tempDir),
                updateService,
                generateToolpath: null,
                openExternalUri: _ => { });

            await vm.CheckForUpdatesCommand.ExecuteAsync(null);

            Assert.Single(dialogs.ConfirmInfoDialogs);
            Assert.Empty(dialogs.InfoDialogs);
            Assert.Equal(0, updateService.DownloadAndApplyCalls);
            Assert.False(vm.IsCheckingForUpdates);
            Assert.False(vm.IsDownloadingUpdate);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("https://github.com/janhruby/BeamScribe/releases/tag/v2.2.0", "https://github.com/janhruby/BeamScribe/releases/tag/v2.2.0")]
    [InlineData(null, "https://github.com/janhruby/BeamScribe/releases/latest")]
    public async Task CheckForUpdatesCommand_UninstalledAndConfirmed_OpensReleaseOrFallbackUrl(
        string? releaseUrl,
        string expectedUrl)
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var dialogs = new RecordingDialogService { ConfirmInfoResult = true };
            var updateService = new FakeUpdateService
            {
                IsInstalled = false,
                RepositoryUrl = "https://github.com/janhruby/BeamScribe/",
                CheckResult = new AppUpdateCheckResult(
                    AppUpdateStatus.UpdateAvailable,
                    TargetVersion: "2.2.0",
                    ReleaseUrl: releaseUrl)
            };
            var openedUris = new List<Uri>();

            using var vm = MainViewModelTestHarness.CreateMainViewModel(
                dialogs,
                new JsonStore(tempDir),
                updateService,
                generateToolpath: null,
                openExternalUri: openedUris.Add);

            await vm.CheckForUpdatesCommand.ExecuteAsync(null);

            var confirm = Assert.Single(dialogs.ConfirmInfoDialogs);
            Assert.Equal("Update Available", confirm.Title);
            Assert.Contains("Open the GitHub Releases page to download it?", confirm.Message);
            var opened = Assert.Single(openedUris);
            Assert.Equal(expectedUrl, opened.AbsoluteUri);
            Assert.Equal(0, updateService.DownloadAndApplyCalls);
            Assert.False(vm.IsCheckingForUpdates);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task CheckForUpdatesCommand_UninstalledAndDeclined_DoesNotOpenUrl()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var dialogs = new RecordingDialogService { ConfirmInfoResult = false };
            var updateService = new FakeUpdateService
            {
                IsInstalled = false,
                CheckResult = new AppUpdateCheckResult(
                    AppUpdateStatus.UpdateAvailable,
                    TargetVersion: "2.2.0",
                    ReleaseUrl: null)
            };
            var openedUris = new List<Uri>();

            using var vm = MainViewModelTestHarness.CreateMainViewModel(
                dialogs,
                new JsonStore(tempDir),
                updateService,
                generateToolpath: null,
                openExternalUri: openedUris.Add);

            await vm.CheckForUpdatesCommand.ExecuteAsync(null);

            Assert.Single(dialogs.ConfirmInfoDialogs);
            Assert.Empty(openedUris);
            Assert.False(vm.IsCheckingForUpdates);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ApplyBannerUpdateCommand_InstalledAndLaserActive_ShowsSafetyWarningWithoutConfirmOrDownload(
        bool isJobRunning,
        bool isLaserFiring)
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var dialogs = new RecordingDialogService { ConfirmInfoResult = true };
            var updateService = new FakeUpdateService
            {
                IsInstalled = true,
                CheckResult = new AppUpdateCheckResult(AppUpdateStatus.UpdateAvailable, TargetVersion: "2.3.0")
            };

            using var vm = MainViewModelTestHarness.CreateMainViewModel(
                dialogs,
                new JsonStore(tempDir),
                updateService,
                generateToolpath: null,
                openExternalUri: _ => { });

            vm.CheckForUpdatesOnStartup = true;
            await vm.CheckForUpdatesInBackgroundAsync();

            vm.Machine.IsJobRunning = isJobRunning;
            vm.Machine.IsLaserFiring = isLaserFiring;

            await vm.ApplyBannerUpdateCommand.ExecuteAsync(null);

            var info = Assert.Single(dialogs.InfoDialogs);
            Assert.Equal("Update Available", info.Title);
            Assert.Contains("BeamScribe v2.3.0 is available.", info.Message);
            Assert.Contains("Please stop the active laser job before installing the update.", info.Message);
            Assert.Empty(dialogs.ConfirmInfoDialogs);
            Assert.Equal(0, updateService.DownloadAndApplyCalls);
            Assert.False(vm.IsDownloadingUpdate);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ApplyBannerUpdateCommand_InstalledAndIdle_DownloadsWithoutConfirmationPrompt()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var dialogs = new RecordingDialogService { ConfirmInfoResult = false };
            var updateService = new FakeUpdateService
            {
                IsInstalled = true,
                CheckResult = new AppUpdateCheckResult(AppUpdateStatus.UpdateAvailable, TargetVersion: "2.3.0")
            };

            using var vm = MainViewModelTestHarness.CreateMainViewModel(
                dialogs,
                new JsonStore(tempDir),
                updateService,
                generateToolpath: null,
                openExternalUri: _ => { });

            vm.CheckForUpdatesOnStartup = true;
            await vm.CheckForUpdatesInBackgroundAsync();

            await vm.ApplyBannerUpdateCommand.ExecuteAsync(null);

            Assert.Empty(dialogs.ConfirmInfoDialogs);
            Assert.Empty(dialogs.InfoDialogs);
            Assert.Equal(1, updateService.DownloadAndApplyCalls);
            Assert.False(vm.IsDownloadingUpdate);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("https://github.com/janhruby/BeamScribe/releases/tag/v2.4.0", "https://github.com/janhruby/BeamScribe/releases/tag/v2.4.0")]
    [InlineData(null, "https://github.com/janhruby/BeamScribe/releases/latest")]
    public async Task ApplyBannerUpdateCommand_Uninstalled_OpensReleaseOrFallbackUrlWithoutConfirmationPrompt(
        string? releaseUrl,
        string expectedUrl)
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var dialogs = new RecordingDialogService { ConfirmInfoResult = false };
            var updateService = new FakeUpdateService
            {
                IsInstalled = false,
                RepositoryUrl = "https://github.com/janhruby/BeamScribe/",
                CheckResult = new AppUpdateCheckResult(
                    AppUpdateStatus.UpdateAvailable,
                    TargetVersion: "2.4.0",
                    ReleaseUrl: releaseUrl)
            };
            var openedUris = new List<Uri>();

            using var vm = MainViewModelTestHarness.CreateMainViewModel(
                dialogs,
                new JsonStore(tempDir),
                updateService,
                generateToolpath: null,
                openExternalUri: openedUris.Add);

            vm.CheckForUpdatesOnStartup = true;
            await vm.CheckForUpdatesInBackgroundAsync();

            await vm.ApplyBannerUpdateCommand.ExecuteAsync(null);

            Assert.Empty(dialogs.ConfirmInfoDialogs);
            var opened = Assert.Single(openedUris);
            Assert.Equal(expectedUrl, opened.AbsoluteUri);
            Assert.Equal(0, updateService.DownloadAndApplyCalls);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
