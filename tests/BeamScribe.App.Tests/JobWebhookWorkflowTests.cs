using System.Collections.Concurrent;
using System.IO;
using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Grbl;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;
using BeamScribe.Core.Webhooks;

using BeamScribe.App.Tests.TestFakes;

namespace BeamScribe.App.Tests;

public class JobWebhookWorkflowTests
{
    private sealed class StubDialogService : IDialogService
    {
        public bool PreBurnResult { get; set; } = true;
        public bool ConfirmWarningResult { get; set; } = true;
        public List<(string Message, string Title)> ErrorCalls { get; } = [];

        public void ShowInfo(string message, string title) { }
        public void ShowError(string message, string title) => ErrorCalls.Add((message, title));
        public bool ConfirmInfo(string message, string title) => true;
        public bool ConfirmWarning(string message, string title) => ConfirmWarningResult;
        public UnsavedChangesChoice ConfirmUnsavedChanges(string documentName, string actionDescription) => UnsavedChangesChoice.Cancel;
        public CustomGCodeImportChoice ConfirmImportedCustomGCode(IReadOnlyList<ImportedProfileCustomGCode> profilesWithCustomGCode) => CustomGCodeImportChoice.AcceptCustomGCode;
        public bool ShowPreBurnConfirmation(PreBurnSummary summary) => PreBurnResult;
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

    private sealed class RecordingWebhookClient : IJobWebhookClient
    {
        public List<(string Url, JobWebhookEvent Event, JobWebhookPayload Payload)> Calls { get; } = [];
        public Func<JobWebhookEvent, JobWebhookPayload, CancellationToken, Task<JobWebhookDispatchResult>>? OnSend { get; set; }

        public Task<JobWebhookDispatchResult> SendAsync(
            string urlTemplate,
            JobWebhookEvent webhookEvent,
            JobWebhookPayload payload,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            lock (Calls)
            {
                Calls.Add((urlTemplate, webhookEvent, payload));
            }

            if (OnSend is not null)
            {
                return OnSend(webhookEvent, payload, cancellationToken);
            }

            return Task.FromResult(new JobWebhookDispatchResult(true, 200));
        }
    }

    private sealed class RecordingGrblTransport : IGrblTransport
    {
        public bool IsConnected { get; private set; }
        public string PortName { get; private set; } = string.Empty;
        public ConcurrentQueue<string> SentLines { get; } = new();
        public List<byte> RealtimeBytes { get; } = [];
        public Func<string, CancellationToken, Task>? OnSendLine { get; set; }
        public Action<byte>? OnRealtimeByte { get; set; }

        public event Action<string>? LineReceived;
#pragma warning disable CS0067
        public event Action<string>? ErrorOccurred;
#pragma warning restore CS0067

        public Task ConnectAsync(string port, int baudRate, CancellationToken ct = default)
        {
            IsConnected = true;
            PortName = port;
            return Task.CompletedTask;
        }

        public Task DisconnectAsync()
        {
            IsConnected = false;
            return Task.CompletedTask;
        }

        public async Task SendLineAsync(string line, CancellationToken ct = default)
        {
            SentLines.Enqueue(line);
            if (OnSendLine is not null)
            {
                await OnSendLine(line, ct);
            }
            LineReceived?.Invoke("ok");
        }

        public void SendRealtimeByte(byte value)
        {
            lock (RealtimeBytes)
            {
                RealtimeBytes.Add(value);
            }
            OnRealtimeByte?.Invoke(value);
        }

        public void EmitLine(string line) => LineReceived?.Invoke(line);

        public void Dispose() { }
    }

    private static string CreateTempDirectory()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"BeamScribe_WebhookTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static (LaserDocument Doc, ToolpathJob Job) CreateSimpleJob(AirAssistMode airAssist = AirAssistMode.M8Flood)
    {
        var doc = LaserDocument.CreateDefault();
        doc.Layers[0].AirAssistMode = airAssist;
        var job = new ToolpathJob { Bounds = new Rect2D(0, 0, 10, 10), EstimatedDuration = TimeSpan.FromSeconds(12) };
        job.LayerAirAssistModes[doc.Layers[0].Id] = airAssist;
        job.Moves.Add(new ToolpathMove(new Point2D(0, 0), new Point2D(10, 10), false, false, 1000, 500, doc.Layers[0].Id));
        return (doc, job);
    }

    [Fact]
    public async Task StartJob_SendsJobStartBeforeHomingAndGCode_AndJobEndAfterPostGCode()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var (doc, job) = CreateSimpleJob(AirAssistMode.M8Flood);
            var machine = new MachineProfile
            {
                Name = "Test Laser",
                HasHoming = true,
                HomeBeforeStart = true,
                StatusPollIntervalMs = 0,
                JobStartGCode = "G21\nM5\nG4 P3",
                JobEndGCode = "G4 P15\nM2",
                EnableJobWebhooks = true,
                JobWebhookUrl = "http://homeassistant.local:8123/api/webhook/beamscribe",
                JobWebhookTimeoutSeconds = 5,
                AbortJobOnStartWebhookFailure = true
            };

            var sequence = new List<string>();
            var transport = new RecordingGrblTransport
            {
                OnSendLine = (line, _) =>
                {
                    sequence.Add($"tx:{line}");
                    return Task.CompletedTask;
                }
            };
            var webhooks = new RecordingWebhookClient
            {
                OnSend = (evt, _, _) =>
                {
                    sequence.Add($"webhook:{evt.ToEventName()}");
                    return Task.FromResult(new JobWebhookDispatchResult(true, 200));
                }
            };
            var dialogs = new StubDialogService();
            using var grbl = new GrblController(transportFactory: _ => transport);
            await grbl.ConnectAsync("COM5", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

            using var vm = MainViewModelTestHarness.CreateMachineControlViewModel(
                () => doc,
                () => machine,
                new AppSettings(),
                new JsonStore(tempDir),
                dialogs,
                (_, _, _) => job,
                grbl,
                webhooks);
            vm.IsConnected = true;
            vm.SelectedPort = "COM5";

            await vm.StartJobCommand.ExecuteAsync(null);

            Assert.Equal(2, webhooks.Calls.Count);
            Assert.Equal(JobWebhookEvent.JobStart, webhooks.Calls[0].Event);
            Assert.True(webhooks.Calls[0].Payload.UsesNativeAirAssist);
            Assert.Equal(JobWebhookEvent.JobEnd, webhooks.Calls[1].Event);

            Assert.Equal("webhook:job_start", sequence[0]);
            Assert.Equal("tx:$H", sequence[1]);
            Assert.Contains("tx:G4 P3", sequence);
            Assert.Contains("tx:M8", sequence);
            Assert.Contains("tx:M9", sequence);
            Assert.Contains("tx:G4 P15", sequence);
            Assert.Equal("webhook:job_end", sequence[^1]);
            Assert.Empty(dialogs.ErrorCalls);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task StartJob_AbortsOrContinuesBasedOnStartWebhookFailureSetting()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var (doc, job) = CreateSimpleJob(AirAssistMode.Off);
            var machine = new MachineProfile
            {
                Name = "Test Laser",
                HasHoming = true,
                HomeBeforeStart = true,
                StatusPollIntervalMs = 0,
                EnableJobWebhooks = true,
                JobWebhookUrl = "http://homeassistant.local:8123/api/webhook/beamscribe",
                AbortJobOnStartWebhookFailure = true
            };

            var transport = new RecordingGrblTransport();
            var webhooks = new RecordingWebhookClient
            {
                OnSend = (evt, _, _) => Task.FromResult(
                    evt == JobWebhookEvent.JobStart
                        ? new JobWebhookDispatchResult(false, 503, "HTTP 503 Unavailable")
                        : new JobWebhookDispatchResult(true, 200))
            };
            var dialogs = new StubDialogService();
            using var grbl = new GrblController(transportFactory: _ => transport);
            await grbl.ConnectAsync("COM5", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

            using var vm = MainViewModelTestHarness.CreateMachineControlViewModel(
                () => doc,
                () => machine,
                new AppSettings(),
                new JsonStore(tempDir),
                dialogs,
                (_, _, _) => job,
                grbl,
                webhooks);
            vm.IsConnected = true;
            vm.SelectedPort = "COM5";

            await vm.StartJobCommand.ExecuteAsync(null);
            Assert.Single(webhooks.Calls);
            Assert.Equal(JobWebhookEvent.JobStart, webhooks.Calls[0].Event);
            Assert.Empty(transport.SentLines);
            Assert.Single(dialogs.ErrorCalls);

            // Now allow continuing on start failure
            machine.AbortJobOnStartWebhookFailure = false;
            webhooks.Calls.Clear();
            dialogs.ErrorCalls.Clear();

            await vm.StartJobCommand.ExecuteAsync(null);
            Assert.Equal(2, webhooks.Calls.Count);
            Assert.Equal(JobWebhookEvent.JobStart, webhooks.Calls[0].Event);
            Assert.Equal(JobWebhookEvent.JobEnd, webhooks.Calls[1].Event);
            Assert.NotEmpty(transport.SentLines);
            Assert.Empty(dialogs.ErrorCalls);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task StartJob_StreamErrorSendsJobError_AndFrameDoesNotSendWebhooks()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var (doc, job) = CreateSimpleJob(AirAssistMode.Off);
            var machine = new MachineProfile
            {
                Name = "Test Laser",
                HasHoming = false,
                StatusPollIntervalMs = 0,
                EnableJobWebhooks = true,
                JobWebhookUrl = "http://homeassistant.local:8123/api/webhook/beamscribe",
                AbortJobOnStartWebhookFailure = true
            };

            var transport = new RecordingGrblTransport();
            var webhooks = new RecordingWebhookClient();
            var dialogs = new StubDialogService();
            using var grbl = new GrblController(transportFactory: _ => transport);
            await grbl.ConnectAsync("COM5", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

            using var vm = MainViewModelTestHarness.CreateMachineControlViewModel(
                () => doc,
                () => machine,
                new AppSettings(),
                new JsonStore(tempDir),
                dialogs,
                (_, _, _) => job,
                grbl,
                webhooks);
            vm.IsConnected = true;
            vm.SelectedPort = "COM5";

            // Frame must NOT send webhooks
            await vm.RunFrameCommand.ExecuteAsync(null);
            Assert.Empty(webhooks.Calls);

            // Stream error must trigger job_error
            transport.OnSendLine = (_, _) => throw new InvalidOperationException("Serial write failed");
            await vm.StartJobCommand.ExecuteAsync(null);

            Assert.Equal(2, webhooks.Calls.Count);
            Assert.Equal(JobWebhookEvent.JobStart, webhooks.Calls[0].Event);
            Assert.Equal(JobWebhookEvent.JobError, webhooks.Calls[1].Event);
            Assert.Contains("Serial write failed", webhooks.Calls[1].Payload.Reason);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task EmergencyStopDuringJob_SendsJobEStopWithoutBlockingReset()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var (doc, job) = CreateSimpleJob(AirAssistMode.M8Flood);
            var machine = new MachineProfile
            {
                Name = "Test Laser",
                HasHoming = false,
                StatusPollIntervalMs = 0,
                EnableJobWebhooks = true,
                JobWebhookUrl = "http://homeassistant.local:8123/api/webhook/beamscribe",
                AbortJobOnStartWebhookFailure = true
            };

            var lineStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var transport = new RecordingGrblTransport
            {
                OnSendLine = async (line, ct) =>
                {
                    if (line.StartsWith("G1 ", StringComparison.Ordinal))
                    {
                        lineStarted.TrySetResult();
                        await Task.Delay(TimeSpan.FromSeconds(10), ct);
                    }
                }
            };
            var webhooks = new RecordingWebhookClient();
            var dialogs = new StubDialogService();
            using var grbl = new GrblController(transportFactory: _ => transport);
            await grbl.ConnectAsync("COM5", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

            using var vm = MainViewModelTestHarness.CreateMachineControlViewModel(
                () => doc,
                () => machine,
                new AppSettings(),
                new JsonStore(tempDir),
                dialogs,
                (_, _, _) => job,
                grbl,
                webhooks);
            vm.IsConnected = true;
            vm.SelectedPort = "COM5";

            Task jobTask = vm.StartJobCommand.ExecuteAsync(null);
            await lineStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            await vm.EmergencyStopCommand.ExecuteAsync(null);
            await jobTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            Assert.Equal(2, webhooks.Calls.Count);
            Assert.Equal(JobWebhookEvent.JobStart, webhooks.Calls[0].Event);
            Assert.Equal(JobWebhookEvent.JobEStop, webhooks.Calls[1].Event);
            Assert.Contains("Emergency stop", webhooks.Calls[1].Payload.Reason);
            Assert.False(vm.IsMistCoolantActive);
            Assert.False(vm.IsFloodCoolantActive);
            Assert.Contains((byte)0x18, transport.RealtimeBytes);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task CoolantCommandsAndStatus_SendM7M8M9AndUpdateActiveFlags()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var (doc, _) = CreateSimpleJob(AirAssistMode.Off);
            var machine = new MachineProfile { StatusPollIntervalMs = 0 };
            var transport = new RecordingGrblTransport();
            using var grbl = new GrblController(transportFactory: _ => transport);
            await grbl.ConnectAsync("COM5", 115200, new GrblConnectionOptions(StatusPollIntervalMs: 0), TestContext.Current.CancellationToken);

            using var vm = MainViewModelTestHarness.CreateMachineControlViewModel(
                () => doc,
                () => machine,
                new AppSettings(),
                new JsonStore(tempDir),
                new StubDialogService(),
                generateToolpath: null,
                grbl: grbl,
                webhookClient: new RecordingWebhookClient());
            vm.IsConnected = true;

            await vm.EnableMistCoolantCommand.ExecuteAsync(null);
            await vm.EnableFloodCoolantCommand.ExecuteAsync(null);
            await vm.DisableCoolantCommand.ExecuteAsync(null);

            Assert.Equal(new[] { "M7", "M8", "M9" }, transport.SentLines.ToArray());

            vm.ApplyGrblStatus(new GrblStatus(GrblState.Run, default, default, default, 1000, 500, MistCoolantActive: true, FloodCoolantActive: true));
            Assert.True(vm.IsMistCoolantActive);
            Assert.True(vm.IsFloodCoolantActive);

            vm.ApplyGrblStatus(new GrblStatus(GrblState.Idle, default, default, default, 0, 0, MistCoolantActive: false, FloodCoolantActive: false));
            Assert.False(vm.IsMistCoolantActive);
            Assert.False(vm.IsFloodCoolantActive);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task StartJob_WaitsForMachineIdleBeforeFiringJobEndWebhook()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var (doc, job) = CreateSimpleJob(AirAssistMode.Off);
            var machine = new MachineProfile
            {
                Name = "Long Line Laser",
                HasHoming = false,
                HomeBeforeStart = false,
                StatusPollIntervalMs = 100,
                PollStatusDuringJob = false,
                EnableJobWebhooks = true,
                JobWebhookUrl = "http://homeassistant.local:8123/api/webhook/beamscribe",
                JobWebhookTimeoutSeconds = 5,
                AbortJobOnStartWebhookFailure = true
            };

            var waitingInRun = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var allowMachineIdle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            RecordingGrblTransport? transport = null;
            transport = new RecordingGrblTransport
            {
                OnRealtimeByte = b =>
                {
                    if (b != (byte)'?') return;
                    if (!allowMachineIdle.Task.IsCompleted)
                    {
                        transport!.EmitLine("<Run|MPos:50.000,0.000,0.000|FS:300,500>");
                        waitingInRun.TrySetResult();
                    }
                    else
                    {
                        transport!.EmitLine("<Idle|MPos:200.000,0.000,0.000|FS:0,0>");
                    }
                }
            };
            var webhooks = new RecordingWebhookClient();
            var dialogs = new StubDialogService();
            using var grbl = new GrblController(transportFactory: _ => transport);
            await grbl.ConnectAsync(
                "COM5",
                115200,
                new GrblConnectionOptions(StatusPollIntervalMs: 100, PollStatusDuringJob: false),
                TestContext.Current.CancellationToken);

            using var vm = MainViewModelTestHarness.CreateMachineControlViewModel(
                () => doc,
                () => machine,
                new AppSettings(),
                new JsonStore(tempDir),
                dialogs,
                (_, _, _) => job,
                grbl,
                webhooks);
            vm.IsConnected = true;
            vm.SelectedPort = "COM5";

            Task jobTask = vm.StartJobCommand.ExecuteAsync(null);
            await waitingInRun.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            // All G-code lines have been streamed and ACKed, yet machine is still moving (Run):
            // job_end must NOT have fired yet.
            Assert.Single(webhooks.Calls);
            Assert.Equal(JobWebhookEvent.JobStart, webhooks.Calls[0].Event);
            Assert.False(jobTask.IsCompleted);

            allowMachineIdle.TrySetResult();
            await jobTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            Assert.Equal(2, webhooks.Calls.Count);
            Assert.Equal(JobWebhookEvent.JobStart, webhooks.Calls[0].Event);
            Assert.Equal(JobWebhookEvent.JobEnd, webhooks.Calls[1].Event);
            Assert.Equal("Job complete", vm.JobProgressText);
            Assert.Empty(dialogs.ErrorCalls);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task StartJob_AlarmWhileWaitingForIdle_FiresJobErrorInsteadOfJobEnd()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var (doc, job) = CreateSimpleJob(AirAssistMode.Off);
            var machine = new MachineProfile
            {
                Name = "Test Laser",
                HasHoming = false,
                HomeBeforeStart = false,
                StatusPollIntervalMs = 100,
                PollStatusDuringJob = false,
                EnableJobWebhooks = true,
                JobWebhookUrl = "http://homeassistant.local:8123/api/webhook/beamscribe",
                JobWebhookTimeoutSeconds = 5,
                AbortJobOnStartWebhookFailure = true
            };

            int pollCount = 0;
            RecordingGrblTransport? transport = null;
            transport = new RecordingGrblTransport
            {
                OnRealtimeByte = b =>
                {
                    if (b != (byte)'?') return;
                    if (Interlocked.Increment(ref pollCount) == 1)
                    {
                        transport!.EmitLine("<Run|MPos:50.000,0.000,0.000|FS:300,500>");
                    }
                    else
                    {
                        transport!.EmitLine("<Alarm|MPos:55.000,0.000,0.000|FS:0,0>");
                    }
                }
            };
            var webhooks = new RecordingWebhookClient();
            var dialogs = new StubDialogService();
            using var grbl = new GrblController(transportFactory: _ => transport);
            await grbl.ConnectAsync(
                "COM5",
                115200,
                new GrblConnectionOptions(StatusPollIntervalMs: 100, PollStatusDuringJob: false),
                TestContext.Current.CancellationToken);

            using var vm = MainViewModelTestHarness.CreateMachineControlViewModel(
                () => doc,
                () => machine,
                new AppSettings(),
                new JsonStore(tempDir),
                dialogs,
                (_, _, _) => job,
                grbl,
                webhooks);
            vm.IsConnected = true;
            vm.SelectedPort = "COM5";

            await vm.StartJobCommand.ExecuteAsync(null);

            Assert.Equal(2, webhooks.Calls.Count);
            Assert.Equal(JobWebhookEvent.JobStart, webhooks.Calls[0].Event);
            Assert.Equal(JobWebhookEvent.JobError, webhooks.Calls[1].Event);
            Assert.Contains("Alarm", webhooks.Calls[1].Payload.Reason, StringComparison.OrdinalIgnoreCase);
            Assert.Single(dialogs.ErrorCalls);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task StartJob_EmergencyStopWhileWaitingForIdle_FiresJobEStopInsteadOfJobEnd()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var (doc, job) = CreateSimpleJob(AirAssistMode.Off);
            var machine = new MachineProfile
            {
                Name = "Test Laser",
                HasHoming = false,
                HomeBeforeStart = false,
                StatusPollIntervalMs = 100,
                PollStatusDuringJob = false,
                EnableJobWebhooks = true,
                JobWebhookUrl = "http://homeassistant.local:8123/api/webhook/beamscribe",
                JobWebhookTimeoutSeconds = 5,
                AbortJobOnStartWebhookFailure = true
            };

            var waitingInRun = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            RecordingGrblTransport? transport = null;
            transport = new RecordingGrblTransport
            {
                OnRealtimeByte = b =>
                {
                    if (b == (byte)'?')
                    {
                        transport!.EmitLine("<Run|MPos:50.000,0.000,0.000|FS:300,500>");
                        waitingInRun.TrySetResult();
                    }
                }
            };
            var webhooks = new RecordingWebhookClient();
            var dialogs = new StubDialogService();
            using var grbl = new GrblController(transportFactory: _ => transport);
            await grbl.ConnectAsync(
                "COM5",
                115200,
                new GrblConnectionOptions(StatusPollIntervalMs: 100, PollStatusDuringJob: false),
                TestContext.Current.CancellationToken);

            using var vm = MainViewModelTestHarness.CreateMachineControlViewModel(
                () => doc,
                () => machine,
                new AppSettings(),
                new JsonStore(tempDir),
                dialogs,
                (_, _, _) => job,
                grbl,
                webhooks);
            vm.IsConnected = true;
            vm.SelectedPort = "COM5";

            Task jobTask = vm.StartJobCommand.ExecuteAsync(null);
            await waitingInRun.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            await vm.EmergencyStopCommand.ExecuteAsync(null);
            await jobTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            Assert.Equal(2, webhooks.Calls.Count);
            Assert.Equal(JobWebhookEvent.JobStart, webhooks.Calls[0].Event);
            Assert.Equal(JobWebhookEvent.JobEStop, webhooks.Calls[1].Event);
            Assert.Contains("Emergency stop", webhooks.Calls[1].Payload.Reason, StringComparison.OrdinalIgnoreCase);
            Assert.Contains((byte)0x18, transport.RealtimeBytes);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
