using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BeamScribe.App.Controls;
using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;

namespace BeamScribe.App.Tests;

public class AsyncWorkflowAndDragDeferralTests
{
    private sealed class RecordingDialogService : IDialogService
    {
        public int PreviewCalls { get; private set; }
        public int SaveCalls { get; private set; }
        public int InfoCalls { get; private set; }
        public int ErrorCalls { get; private set; }
        public string? SavePathToReturn { get; set; }

        public void ShowInfo(string message, string title) => InfoCalls++;
        public void ShowError(string message, string title) => ErrorCalls++;
        public bool ConfirmInfo(string message, string title) => true;
        public bool ConfirmWarning(string message, string title) => true;
        public string? OpenFile(string filter) => null;
        public string? SaveFile(string filter, string defaultExt, string fileName)
        {
            SaveCalls++;
            return SavePathToReturn;
        }
        public TextDialogResult? ShowTextDialog() => null;
        public GridArrayDialogResult? ShowGridArrayDialog() => null;
        public void ShowPresetsDialog(JsonStore store, LaserLayer? targetLayer, Action onApplied, Action? onBeforeApply = null) { }
        public MachineProfile? ShowMachineSettingsDialog(JsonStore store, Guid? activeProfileId) => null;
        public void ShowGCodePreview(ToolpathJob job, MachineProfile machine, IEnumerable<LaserLayer> layers, IReadOnlyList<string> gcode) => PreviewCalls++;
        public bool ShowImportValidationDialog(string fileName, ImportResult result) => true;
        public void ShowAboutDialog(AboutDialogInfo info, Action? onCheckForUpdates = null) { }
    }

    private sealed class StubUpdateService : IAppUpdateService
    {
        public string CurrentVersion => "0.0.0-test";
        public string RepositoryUrl => "https://github.com/janhruby/BeamScribe";
        public bool IsInstalled => false;

        public Task<AppUpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
            => Task.FromResult(new AppUpdateCheckResult(AppUpdateStatus.NotInstalled));

        public Task DownloadAndApplyUpdateAsync(Action<int>? onProgress = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    [Fact]
    public void LaserCanvasControl_DragMoveResizeRotate_DeferOverlayRebuildUntilCommit()
    {
        RunOnStaThread(() =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeDragTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new JsonStore(tempDir);
                var dialogs = new RecordingDialogService();
                int generateCalls = 0;
                var realGenerator = new ToolpathGenerator();

                using var vm = new MainViewModel(
                    dialogs,
                    store,
                    new StubUpdateService(),
                    generateToolpath: (doc, profile, ct) =>
                    {
                        Interlocked.Increment(ref generateCalls);
                        return realGenerator.Generate(doc, profile, ct);
                    });

                var rect = new RectangleShape
                {
                    LayerId = vm.Document.Layers[0].Id,
                    LocalWidth = 20,
                    LocalHeight = 10,
                    Transform = Matrix2D.CreateTranslation(10, 10)
                };
                vm.Document.Shapes.Add(rect);
                vm.Selection.SelectSingle(rect.Id);

                var canvas = new LaserCanvasControl();
                vm.AttachCanvas(canvas);
                vm.ShowToolpathOverlay = true;
                vm.LastOverlayBuildTask?.GetAwaiter().GetResult();

                Interlocked.Exchange(ref generateCalls, 0);

                // Move drag: multiple pointer moves must NOT trigger ToolpathGenerator.Generate
                canvas.BeginMoveDragForTest(new Point2D(15, 15));
                canvas.ApplyMoveDrag(new Point2D(25, 15));
                canvas.ApplyMoveDrag(new Point2D(35, 20));
                Assert.Equal(0, Volatile.Read(ref generateCalls));
                Assert.Equal("30.00", vm.TransformBar.NumX);

                // Commit triggers exactly one rebuild
                canvas.CommitMutationDrag();
                vm.LastOverlayBuildTask?.GetAwaiter().GetResult();
                Assert.Equal(1, Volatile.Read(ref generateCalls));

                // Resize drag: multiple pointer moves must NOT trigger ToolpathGenerator.Generate
                Interlocked.Exchange(ref generateCalls, 0);
                canvas.BeginResizeDragForTest(handleIndex: 4, new Point2D(50, 20));
                canvas.ApplyResizeDrag(new Point2D(60, 20));
                canvas.ApplyResizeDrag(new Point2D(70, 20));
                Assert.Equal(0, Volatile.Read(ref generateCalls));

                canvas.CommitMutationDrag();
                vm.LastOverlayBuildTask?.GetAwaiter().GetResult();
                Assert.Equal(1, Volatile.Read(ref generateCalls));

                // Rotate drag: multiple pointer moves must NOT trigger ToolpathGenerator.Generate
                Interlocked.Exchange(ref generateCalls, 0);
                canvas.BeginRotateDragForTest(new Point2D(50, 35));
                canvas.ApplyRotateDrag(new Point2D(60, 30));
                canvas.ApplyRotateDrag(new Point2D(65, 20));
                Assert.Equal(0, Volatile.Read(ref generateCalls));

                canvas.CommitMutationDrag();
                vm.LastOverlayBuildTask?.GetAwaiter().GetResult();
                Assert.Equal(1, Volatile.Read(ref generateCalls));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        });
    }

    [Fact]
    public Task MainViewModel_ExportAndPreviewCommands_RunOffCallerThreadAndBlockReEntry()
    {
        return RunOnStaThreadAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeAsyncExportTest_" + Guid.NewGuid().ToString("N"));
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                var store = new JsonStore(tempDir);
                var dialogs = new RecordingDialogService();
                int workerThreadId = -1;
                bool workerWasThreadPoolThread = false;
                int generateCount = 0;
                var realGenerator = new ToolpathGenerator();

                using var vm = new MainViewModel(
                    dialogs,
                    store,
                    new StubUpdateService(),
                    generateToolpath: (doc, profile, ct) =>
                    {
                        Volatile.Write(ref workerThreadId, Environment.CurrentManagedThreadId);
                        Volatile.Write(ref workerWasThreadPoolThread, Thread.CurrentThread.IsThreadPoolThread);
                        Interlocked.Increment(ref generateCount);
                        started.TrySetResult();
                        release.Task.GetAwaiter().GetResult();
                        return realGenerator.Generate(doc, profile, ct);
                    });

                vm.Document.Shapes.Add(new RectangleShape
                {
                    LayerId = vm.Document.Layers[0].Id,
                    LocalWidth = 20,
                    LocalHeight = 20,
                    Transform = Matrix2D.CreateTranslation(10, 10)
                });

                int callerThreadId = Environment.CurrentManagedThreadId;
                Assert.False(Thread.CurrentThread.IsThreadPoolThread);

                // Preview command offloads generation off the caller thread and blocks re-entry
                var previewTask = vm.PreviewToolpathCommand.ExecuteAsync(null);
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

                Assert.Equal(callerThreadId, Environment.CurrentManagedThreadId);
                Assert.True(vm.IsGeneratingToolpath);
                Assert.False(vm.ExportGCodeCommand.CanExecute(null));
                Assert.False(vm.PreviewToolpathCommand.CanExecute(null));
                Assert.NotEqual(callerThreadId, Volatile.Read(ref workerThreadId));
                Assert.True(Volatile.Read(ref workerWasThreadPoolThread));

                // Re-entrant export invocation while preview is in flight must be ignored
                await vm.ExportGCodeCommand.ExecuteAsync(null);
                Assert.Equal(1, Volatile.Read(ref generateCount));

                release.TrySetResult();
                await previewTask;

                Assert.Equal(callerThreadId, Environment.CurrentManagedThreadId);
                Assert.False(vm.IsGeneratingToolpath);
                Assert.True(vm.ExportGCodeCommand.CanExecute(null));
                Assert.True(vm.PreviewToolpathCommand.CanExecute(null));
                Assert.Equal(1, Volatile.Read(ref generateCount));
                Assert.Equal(1, dialogs.PreviewCalls);

                // Export command also offloads generation off the caller thread and blocks re-entry
                started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Volatile.Write(ref workerThreadId, -1);
                Volatile.Write(ref workerWasThreadPoolThread, false);

                string exportPath = Path.Combine(tempDir, "exported.gcode");
                dialogs.SavePathToReturn = exportPath;

                var exportTask = vm.ExportGCodeCommand.ExecuteAsync(null);
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

                Assert.Equal(callerThreadId, Environment.CurrentManagedThreadId);
                Assert.True(vm.IsGeneratingToolpath);
                Assert.False(vm.ExportGCodeCommand.CanExecute(null));
                Assert.False(vm.PreviewToolpathCommand.CanExecute(null));
                Assert.NotEqual(callerThreadId, Volatile.Read(ref workerThreadId));
                Assert.True(Volatile.Read(ref workerWasThreadPoolThread));

                // Re-entrant preview invocation while export is in flight must be ignored
                await vm.PreviewToolpathCommand.ExecuteAsync(null);
                Assert.Equal(2, Volatile.Read(ref generateCount));

                release.TrySetResult();
                await exportTask;

                Assert.Equal(callerThreadId, Environment.CurrentManagedThreadId);
                Assert.False(vm.IsGeneratingToolpath);
                Assert.True(vm.ExportGCodeCommand.CanExecute(null));
                Assert.True(vm.PreviewToolpathCommand.CanExecute(null));
                Assert.Equal(2, Volatile.Read(ref generateCount));
                Assert.Equal(1, dialogs.SaveCalls);
                Assert.True(File.Exists(exportPath));
            }
            finally
            {
                release.TrySetResult();
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        });
    }

    [Fact]
    public Task MachineControlViewModel_StartJobAsync_EmergencyStopCancelsToolpathGenerationAndResetsState()
    {
        return RunOnStaThreadAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeMachineAsyncTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var doc = LaserDocument.CreateDefault();
                doc.Shapes.Add(new RectangleShape
                {
                    LayerId = doc.Layers[0].Id,
                    LocalWidth = 20,
                    LocalHeight = 20,
                    Transform = Matrix2D.CreateTranslation(10, 10)
                });
                var machine = new MachineProfile { HomeBeforeStart = false };
                var store = new JsonStore(tempDir);
                var settings = store.LoadSettings();
                var dialogs = new RecordingDialogService();

                var generationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var generationCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                int generationThreadId = -1;
                bool generationWasThreadPoolThread = false;

                using var vm = new MachineControlViewModel(
                    () => doc,
                    () => machine,
                    settings,
                    store,
                    dialogs,
                    generateToolpath: (_, _, ct) =>
                    {
                        Volatile.Write(ref generationThreadId, Environment.CurrentManagedThreadId);
                        Volatile.Write(ref generationWasThreadPoolThread, Thread.CurrentThread.IsThreadPoolThread);
                        generationStarted.TrySetResult();
                        try
                        {
                            Task.Delay(TimeSpan.FromSeconds(10), ct).GetAwaiter().GetResult();
                        }
                        catch (OperationCanceledException)
                        {
                            generationCancelled.TrySetResult();
                            throw;
                        }
                        return new ToolpathJob();
                    });

                await vm.ToggleConnectCommand.ExecuteAsync(null);
                Assert.True(vm.IsConnected);

                int callerThreadId = Environment.CurrentManagedThreadId;
                Assert.False(Thread.CurrentThread.IsThreadPoolThread);

                var startTask = vm.StartJobCommand.ExecuteAsync(null);
                await generationStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

                Assert.Equal(callerThreadId, Environment.CurrentManagedThreadId);
                Assert.True(vm.IsJobRunning);
                Assert.NotEqual(callerThreadId, Volatile.Read(ref generationThreadId));
                Assert.True(Volatile.Read(ref generationWasThreadPoolThread));

                await vm.EmergencyStopCommand.ExecuteAsync(null);
                await generationCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await startTask;

                Assert.False(vm.IsJobRunning);
                Assert.False(vm.IsJobPaused);
                Assert.Equal("E-STOP", vm.JobProgressText);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        });
    }

    private sealed class SingleThreadSynchronizationContext : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();

        public override void Post(SendOrPostCallback d, object? state)
        {
            try
            {
                _queue.Add((d, state));
            }
            catch (InvalidOperationException)
            {
            }
        }

        public override void Send(SendOrPostCallback d, object? state)
            => throw new NotSupportedException("Synchronous Send is not supported.");

        public void Complete() => _queue.CompleteAdding();

        public void RunOnCurrentThread()
        {
            foreach (var (callback, state) in _queue.GetConsumingEnumerable())
            {
                callback(state);
            }
        }

        public void Dispose() => _queue.Dispose();
    }

    private static Task RunOnStaThreadAsync(Func<Task> action)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            using var syncCtx = new SingleThreadSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(syncCtx);
            try
            {
                Task task = action();
                task.ContinueWith(
                    _ => syncCtx.Complete(),
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);

                syncCtx.RunOnCurrentThread();
                task.GetAwaiter().GetResult();
                tcs.TrySetResult();
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(null);
            }
        })
        {
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null)
        {
            throw new AggregateException(failure);
        }
    }
}
