using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using BeamScribe.App.Controls;
using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Grbl;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;

using BeamScribe.App.Tests.TestFakes;

namespace BeamScribe.App.Tests;

[Collection(WpfStaTestCollection.Name)]
public class AsyncWorkflowAndDragDeferralTests
{
    private sealed class RecordingDialogService : IDialogService
    {
        public int PreviewCalls { get; private set; }
        public int OpenCalls { get; private set; }
        public int SaveCalls { get; private set; }
        public int InfoCalls { get; private set; }
        public int ErrorCalls { get; private set; }
        public int ValidationDialogCalls { get; private set; }
        public int OffsetDialogCalls { get; private set; }
        public int GridArrayDialogCalls { get; private set; }
        public int LastInfoThreadId { get; private set; } = -1;
        public int LastErrorThreadId { get; private set; } = -1;
        public int LastValidationDialogThreadId { get; private set; } = -1;
        public string? LastErrorMessage { get; private set; }
        public string? LastErrorTitle { get; private set; }
        public string? LastInfoMessage { get; private set; }
        public string? LastInfoTitle { get; private set; }
        public IReadOnlyList<string>? LastPreviewGCode { get; private set; }
        public string? OpenPathToReturn { get; set; }
        public string? SavePathToReturn { get; set; }
        public OffsetDialogResult? OffsetResultToReturn { get; set; }
        public GridArrayDialogResult? GridArrayResultToReturn { get; set; }
        public bool ValidationDialogResult { get; set; } = true;
        public Action? OnShowInfo { get; set; }
        public Action? OnShowError { get; set; }
        public Action? OnShowGCodePreview { get; set; }

        public void ShowInfo(string message, string title)
        {
            InfoCalls++;
            LastInfoMessage = message;
            LastInfoTitle = title;
            LastInfoThreadId = Environment.CurrentManagedThreadId;
            OnShowInfo?.Invoke();
        }
        public void ShowError(string message, string title)
        {
            ErrorCalls++;
            LastErrorMessage = message;
            LastErrorTitle = title;
            LastErrorThreadId = Environment.CurrentManagedThreadId;
            OnShowError?.Invoke();
        }
        public bool ConfirmInfo(string message, string title) => true;
        public bool ConfirmWarning(string message, string title) => true;
        public UnsavedChangesChoice ConfirmUnsavedChanges(string documentName, string actionDescription) => UnsavedChangesChoice.DontSave;
        public CustomGCodeImportChoice ConfirmImportedCustomGCode(IReadOnlyList<ImportedProfileCustomGCode> profilesWithCustomGCode) => CustomGCodeImportChoice.AcceptCustomGCode;
        public bool ShowPreBurnConfirmation(PreBurnSummary summary) => true;
        public string? OpenFile(string filter)
        {
            OpenCalls++;
            return OpenPathToReturn;
        }
        public string? SaveFile(string filter, string defaultExt, string fileName)
        {
            SaveCalls++;
            return SavePathToReturn;
        }
        public TextDialogResult? ShowTextDialog() => null;
        public GridArrayDialogResult? ShowGridArrayDialog()
        {
            GridArrayDialogCalls++;
            return GridArrayResultToReturn;
        }
        public OffsetDialogResult? ShowOffsetDialog()
        {
            OffsetDialogCalls++;
            return OffsetResultToReturn;
        }
        public void ShowPresetsDialog(LaserLayer? targetLayer, Action onApplied, Action? onBeforeApply = null) { }
        public MachineProfile? ShowMachineSettingsDialog(Guid? activeProfileId) => null;
        public void ShowGCodePreview(ToolpathJob job, MachineProfile machine, IEnumerable<LaserLayer> layers, IReadOnlyList<string> gcode)
        {
            PreviewCalls++;
            LastPreviewGCode = gcode;
            OnShowGCodePreview?.Invoke();
        }
        public bool ShowImportValidationDialog(string fileName, ImportResult result)
        {
            ValidationDialogCalls++;
            LastValidationDialogThreadId = Environment.CurrentManagedThreadId;
            return ValidationDialogResult;
        }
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

                using var vm = MainViewModelTestHarness.CreateMainViewModel(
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
    public void LaserCanvasControl_DragMoveRotateAndMultiResize_ZeroPathRebuildsAndAccurateCommitUndoAndLostCapture()
    {
        RunOnStaThread(() =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeGpuDragTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new JsonStore(tempDir);
                using var vm = MainViewModelTestHarness.CreateMainViewModel(new RecordingDialogService(), store, new StubUpdateService());
                vm.SnapToGrid = false;

                var ellipse1 = new EllipseShape
                {
                    Name = "Ellipse 1",
                    LayerId = vm.Document.Layers[0].Id,
                    LocalWidth = 40,
                    LocalHeight = 40,
                    Transform = Matrix2D.CreateTranslation(20, 20)
                };
                var ellipse2 = new EllipseShape
                {
                    Name = "Ellipse 2",
                    LayerId = vm.Document.Layers[0].Id,
                    LocalWidth = 40,
                    LocalHeight = 40,
                    Transform = Matrix2D.CreateTranslation(80, 20)
                };
                vm.Document.Shapes.Add(ellipse1);
                vm.Document.Shapes.Add(ellipse2);
                vm.Selection.AddRange([ellipse1.Id, ellipse2.Id]);

                var canvas = new LaserCanvasControl();
                vm.AttachCanvas(canvas);
                int undoPushCount = 0;
                canvas.AboutToMutateDocument += _ => undoPushCount++;

                var viewport = new CanvasViewport();
                viewport.ZoomToFit(824, 624, 400, 400);
                using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(824, 624));
                using var renderer = new CanvasRenderer();

                // Initial warm render
                renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, canvas.BuildRenderStateForTest());
                Assert.Equal(2, renderer.LastRebuiltPathCount);
                renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, canvas.BuildRenderStateForTest());
                Assert.Equal(0, renderer.LastRebuiltPathCount);

                var origT1 = ellipse1.Transform;
                var origT2 = ellipse2.Transform;
                var startBounds = vm.Selection.GetSelectionBounds(vm.Document);

                // 1. Move drag: zero SKPath rebuilds, transforms untouched until commit, TransformBar updates live
                canvas.BeginMoveDragForTest(new Point2D(50, 40));
                canvas.ApplyMoveDrag(new Point2D(60, 45));
                Assert.Equal(origT1, ellipse1.Transform);
                Assert.Equal(origT2, ellipse2.Transform);
                Assert.Equal((startBounds.MinX + 10).ToString("0.00", CultureInfo.InvariantCulture), vm.TransformBar.NumX);
                Assert.Equal((startBounds.MinY + 5).ToString("0.00", CultureInfo.InvariantCulture), vm.TransformBar.NumY);
                Assert.Equal(
                    string.Format(CultureInfo.InvariantCulture, "2 items ({0:0.0} × {1:0.0} mm)", startBounds.Width, startBounds.Height),
                    vm.TransformBar.SelectionStatusText);
                renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, canvas.BuildRenderStateForTest());
                Assert.Equal(0, renderer.LastRebuiltPathCount);

                canvas.ApplyMoveDrag(new Point2D(75, 55));
                Assert.Equal(origT1, ellipse1.Transform);
                Assert.Equal((startBounds.MinX + 25).ToString("0.00", CultureInfo.InvariantCulture), vm.TransformBar.NumX);
                Assert.Equal((startBounds.MinY + 15).ToString("0.00", CultureInfo.InvariantCulture), vm.TransformBar.NumY);
                renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, canvas.BuildRenderStateForTest());
                Assert.Equal(0, renderer.LastRebuiltPathCount);
                Assert.False(vm.UndoRedo.CanUndo);

                canvas.CommitMutationDrag();
                Assert.True(vm.UndoRedo.CanUndo);
                Assert.Equal(1, undoPushCount);
                Assert.Equal(Matrix2D.CreateTranslation(45, 35), ellipse1.Transform);
                Assert.Equal(Matrix2D.CreateTranslation(105, 35), ellipse2.Transform);
                Assert.Null(canvas.BuildRenderStateForTest().DragDeltaMatrix);

                // Warm renderer after commit
                renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, canvas.BuildRenderStateForTest());
                Assert.Equal(2, renderer.LastRebuiltPathCount);

                // 2. Rotate drag: zero SKPath rebuilds
                var preRotT1 = ellipse1.Transform;
                var preRotT2 = ellipse2.Transform;
                canvas.BeginRotateDragForTest(new Point2D(95, 75));
                canvas.ApplyRotateDrag(new Point2D(115, 55));
                Assert.Equal(preRotT1, ellipse1.Transform);
                Assert.Equal(preRotT2, ellipse2.Transform);
                renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, canvas.BuildRenderStateForTest());
                Assert.Equal(0, renderer.LastRebuiltPathCount);

                canvas.ApplyRotateDrag(new Point2D(115, 35));
                renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, canvas.BuildRenderStateForTest());
                Assert.Equal(0, renderer.LastRebuiltPathCount);

                canvas.CommitMutationDrag();
                Assert.Equal(2, undoPushCount);
                Assert.NotEqual(preRotT1, ellipse1.Transform);

                // Warm renderer after rotate commit
                renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, canvas.BuildRenderStateForTest());
                Assert.Equal(2, renderer.LastRebuiltPathCount);

                // 3. Multi-shape resize drag: zero SKPath rebuilds
                var preResizeT1 = ellipse1.Transform;
                var preResizeBounds = vm.Selection.GetSelectionBounds(vm.Document);
                canvas.BeginResizeDragForTest(handleIndex: 4, new Point2D(preResizeBounds.MaxX, preResizeBounds.Center.Y));
                canvas.ApplyResizeDrag(new Point2D(preResizeBounds.MaxX + 20, preResizeBounds.Center.Y));
                Assert.Equal(preResizeT1, ellipse1.Transform);
                renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, canvas.BuildRenderStateForTest());
                Assert.Equal(0, renderer.LastRebuiltPathCount);

                canvas.ApplyResizeDrag(new Point2D(preResizeBounds.MaxX + 40, preResizeBounds.Center.Y));
                renderer.Render(surface.Canvas, 824, 824f, 624f, viewport, canvas.BuildRenderStateForTest());
                Assert.Equal(0, renderer.LastRebuiltPathCount);

                canvas.CommitMutationDrag();
                Assert.Equal(3, undoPushCount);
                Assert.NotEqual(preResizeT1, ellipse1.Transform);

                // 4. Undo restores pre-drag state cleanly step by step
                vm.UndoCommand.Execute(null);
                Assert.Equal(preResizeT1, vm.Document.Shapes[0].Transform);
                vm.UndoCommand.Execute(null);
                Assert.Equal(preRotT1, vm.Document.Shapes[0].Transform);
                vm.UndoCommand.Execute(null);
                Assert.Equal(origT1, vm.Document.Shapes[0].Transform);
                Assert.Equal(origT2, vm.Document.Shapes[1].Transform);
                Assert.False(vm.UndoRedo.CanUndo);

                // 5. Lost mouse capture clears preview state and leaves shapes untouched with no undo entry
                vm.Selection.AddRange([vm.Document.Shapes[0].Id, vm.Document.Shapes[1].Id]);
                canvas.BeginMoveDragForTest(new Point2D(50, 40));
                canvas.ApplyMoveDrag(new Point2D(90, 80));
                Assert.NotNull(canvas.BuildRenderStateForTest().DragDeltaMatrix);
                canvas.HandleLostMouseCaptureForTest();
                Assert.Null(canvas.BuildRenderStateForTest().DragDeltaMatrix);
                Assert.Equal(origT1, vm.Document.Shapes[0].Transform);
                Assert.Equal(origT2, vm.Document.Shapes[1].Transform);
                Assert.False(vm.UndoRedo.CanUndo);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        });
    }

    [Fact]
    public void LaserCanvasControl_SingleAxisAlignedRoundedRectResize_UpdatesCornerRadiusLiveAndRestoresOnLostCapture()
    {
        RunOnStaThread(() =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeRoundedResizeTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new JsonStore(tempDir);
                using var vm = MainViewModelTestHarness.CreateMainViewModel(new RecordingDialogService(), store, new StubUpdateService());
                vm.SnapToGrid = false;

                var rect = new RectangleShape
                {
                    Name = "Rounded Box",
                    LayerId = vm.Document.Layers[0].Id,
                    LocalWidth = 40,
                    LocalHeight = 40,
                    CornerRadius = 15,
                    Transform = Matrix2D.CreateTranslation(10, 10)
                };
                vm.Document.Shapes.Add(rect);
                vm.Selection.SelectSingle(rect.Id);

                var canvas = new LaserCanvasControl();
                vm.AttachCanvas(canvas);
                int undoPushCount = 0;
                canvas.AboutToMutateDocument += _ => undoPushCount++;

                // Shrink height to 10mm: CornerRadius must clamp live to 5.00mm
                canvas.BeginResizeDragForTest(handleIndex: 6, new Point2D(30, 50));
                canvas.ApplyResizeDrag(new Point2D(30, 20));
                Assert.Equal(40, rect.LocalWidth, 3);
                Assert.Equal(10, rect.LocalHeight, 3);
                Assert.Equal(5, rect.CornerRadius, 3);
                Assert.Equal("10.00", vm.TransformBar.NumH);
                Assert.Equal("5.00", vm.TransformBar.NumCornerRadius);
                Assert.Null(canvas.BuildRenderStateForTest().DragDeltaMatrix);
                Assert.False(vm.UndoRedo.CanUndo);

                // Lost capture restores original dimensions and original corner radius without pushing undo
                canvas.HandleLostMouseCaptureForTest();
                Assert.Equal(40, rect.LocalWidth, 3);
                Assert.Equal(40, rect.LocalHeight, 3);
                Assert.Equal(15, rect.CornerRadius, 3);
                Assert.False(vm.UndoRedo.CanUndo);

                // Now shrink and commit, then verify Undo restores pre-drag CornerRadius = 15
                canvas.BeginResizeDragForTest(handleIndex: 6, new Point2D(30, 50));
                canvas.ApplyResizeDrag(new Point2D(30, 20));
                canvas.CommitMutationDrag();
                Assert.Equal(1, undoPushCount);
                Assert.True(vm.UndoRedo.CanUndo);
                Assert.Equal(5, rect.CornerRadius, 3);

                vm.UndoCommand.Execute(null);
                var restored = Assert.IsType<RectangleShape>(vm.Document.Shapes[0]);
                Assert.Equal(40, restored.LocalWidth, 3);
                Assert.Equal(40, restored.LocalHeight, 3);
                Assert.Equal(15, restored.CornerRadius, 3);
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

                using var vm = MainViewModelTestHarness.CreateMainViewModel(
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
    public Task MainViewModel_ExportAndPreviewCommands_HandleToolpathLimitExceededAndResetState()
    {
        return RunOnStaThreadAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeToolpathLimitTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new JsonStore(tempDir);
                var dialogs = new RecordingDialogService();
                const string limitMessage = "Move budget exceeded (test limit)";

                using var vm = MainViewModelTestHarness.CreateMainViewModel(
                    dialogs,
                    store,
                    new StubUpdateService(),
                    generateToolpath: (_, _, _) => throw new ToolpathLimitExceededException("MaxMoves", limitMessage));

                var exportWarningTcs = WatchConsoleLine(
                    vm.Machine.ConsoleLines,
                    line => line == $"[WARN] Export G-Code blocked: {limitMessage}");

                await vm.ExportGCodeCommand.ExecuteAsync(null);

                Assert.False(vm.IsGeneratingToolpath);
                Assert.True(vm.ExportGCodeCommand.CanExecute(null));
                Assert.True(vm.PreviewToolpathCommand.CanExecute(null));
                Assert.Equal(1, dialogs.ErrorCalls);
                Assert.Equal(limitMessage, dialogs.LastErrorMessage);
                Assert.Equal("Toolpath Limit Exceeded", dialogs.LastErrorTitle);
                Assert.Equal(0, dialogs.SaveCalls);
                Assert.Equal(0, dialogs.InfoCalls);
                await exportWarningTcs.WaitAsync(TimeSpan.FromSeconds(5));

                var previewWarningTcs = WatchConsoleLine(
                    vm.Machine.ConsoleLines,
                    line => line == $"[WARN] Toolpath preview blocked: {limitMessage}");

                await vm.PreviewToolpathCommand.ExecuteAsync(null);

                Assert.False(vm.IsGeneratingToolpath);
                Assert.True(vm.ExportGCodeCommand.CanExecute(null));
                Assert.True(vm.PreviewToolpathCommand.CanExecute(null));
                Assert.Equal(2, dialogs.ErrorCalls);
                Assert.Equal(limitMessage, dialogs.LastErrorMessage);
                Assert.Equal("Toolpath Limit Exceeded", dialogs.LastErrorTitle);
                Assert.Equal(0, dialogs.PreviewCalls);
                await previewWarningTcs.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        });
    }

    [Fact]
    public Task MainViewModel_ExportAndPreviewCommands_HandleEmptyMovesAndKeepBusyDuringDialogs()
    {
        return RunOnStaThreadAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeEmptyToolpathTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new JsonStore(tempDir);
                var dialogs = new RecordingDialogService();

                using var vm = MainViewModelTestHarness.CreateMainViewModel(
                    dialogs,
                    store,
                    new StubUpdateService(),
                    generateToolpath: (_, _, _) => new ToolpathJob());

                bool busyDuringInfoDialog = false;
                dialogs.OnShowInfo = () => busyDuringInfoDialog = vm.IsGeneratingToolpath;

                await vm.ExportGCodeCommand.ExecuteAsync(null);

                Assert.True(busyDuringInfoDialog);
                Assert.False(vm.IsGeneratingToolpath);
                Assert.True(vm.ExportGCodeCommand.CanExecute(null));
                Assert.True(vm.PreviewToolpathCommand.CanExecute(null));
                Assert.Equal(1, dialogs.InfoCalls);
                Assert.Equal("Nothing to export (no enabled shapes or layers).", dialogs.LastInfoMessage);
                Assert.Equal("Export G-Code", dialogs.LastInfoTitle);
                Assert.Equal(0, dialogs.SaveCalls);

                bool busyDuringPreviewDialog = false;
                dialogs.OnShowGCodePreview = () => busyDuringPreviewDialog = vm.IsGeneratingToolpath;

                await vm.PreviewToolpathCommand.ExecuteAsync(null);

                Assert.True(busyDuringPreviewDialog);
                Assert.False(vm.IsGeneratingToolpath);
                Assert.True(vm.ExportGCodeCommand.CanExecute(null));
                Assert.True(vm.PreviewToolpathCommand.CanExecute(null));
                Assert.Equal(1, dialogs.PreviewCalls);
                Assert.NotNull(dialogs.LastPreviewGCode);
                Assert.Contains("M2", dialogs.LastPreviewGCode);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        });
    }

    [Fact]
    public Task MainViewModel_ExportAndPreviewCommands_ResetIsGeneratingToolpathWhenDialogThrows()
    {
        return RunOnStaThreadAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeDialogThrowTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new JsonStore(tempDir);
                var dialogs = new RecordingDialogService
                {
                    OnShowInfo = () => throw new InvalidOperationException("Info dialog failed"),
                    OnShowGCodePreview = () => throw new InvalidOperationException("Preview dialog failed")
                };

                using var vm = MainViewModelTestHarness.CreateMainViewModel(
                    dialogs,
                    store,
                    new StubUpdateService(),
                    generateToolpath: (_, _, _) => new ToolpathJob());

                await Assert.ThrowsAsync<InvalidOperationException>(() => vm.ExportGCodeCommand.ExecuteAsync(null));
                Assert.False(vm.IsGeneratingToolpath);
                Assert.True(vm.ExportGCodeCommand.CanExecute(null));
                Assert.True(vm.PreviewToolpathCommand.CanExecute(null));

                await Assert.ThrowsAsync<InvalidOperationException>(() => vm.PreviewToolpathCommand.ExecuteAsync(null));
                Assert.False(vm.IsGeneratingToolpath);
                Assert.True(vm.ExportGCodeCommand.CanExecute(null));
                Assert.True(vm.PreviewToolpathCommand.CanExecute(null));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        });
    }

    private static Task<string> WatchConsoleLine(
        ObservableCollection<string> consoleLines,
        Func<string, bool> predicate)
    {
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        NotifyCollectionChangedEventHandler? handler = null;
        handler = (_, _) =>
        {
            for (int i = 0; i < consoleLines.Count; i++)
            {
                string line = consoleLines[i];
                if (predicate(line))
                {
                    consoleLines.CollectionChanged -= handler;
                    tcs.TrySetResult(line);
                    return;
                }
            }
        };

        consoleLines.CollectionChanged += handler;
        return tcs.Task;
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

                using var vm = MainViewModelTestHarness.CreateMachineControlViewModel(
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

    [Fact]
    public Task MachineControlViewModel_RunFrameAsync_EmergencyStopCancelsToolpathGenerationAndResetsState()
    {
        return RunOnStaThreadAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeMachineFrameAsyncTest_" + Guid.NewGuid().ToString("N"));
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

                using var vm = MainViewModelTestHarness.CreateMachineControlViewModel(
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

                var frameTask = vm.RunFrameCommand.ExecuteAsync(null);
                await generationStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

                Assert.Equal(callerThreadId, Environment.CurrentManagedThreadId);
                Assert.True(vm.IsJobRunning);
                Assert.NotEqual(callerThreadId, Volatile.Read(ref generationThreadId));
                Assert.True(Volatile.Read(ref generationWasThreadPoolThread));

                await vm.EmergencyStopCommand.ExecuteAsync(null);
                await generationCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await frameTask;

                Assert.False(vm.IsJobRunning);
                Assert.Equal("E-STOP", vm.JobProgressText);
                Assert.Equal(0, dialogs.ErrorCalls);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        });
    }

    [Fact]
    public Task MachineControlViewModel_RunFrameAsync_EmergencyStopCancelsFramingStreamViaForwardedToken()
    {
        return RunOnStaThreadAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeFrameStreamCancelTest_" + Guid.NewGuid().ToString("N"));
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

                var streamStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var streamCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                bool grblEmergencyStopStarted = false;
                bool cancelledBeforeGrblEmergencyStop = false;

                var transport = new BlockingFrameTransport(
                    streamStarted,
                    streamCancelled,
                    onStreamCancelled: () =>
                        Volatile.Write(ref cancelledBeforeGrblEmergencyStop, !Volatile.Read(ref grblEmergencyStopStarted)));
                var grbl = new GrblController(transportFactory: _ => transport);
                grbl.LogAdded += entry =>
                {
                    if (entry.Text.Contains("EMERGENCY STOP", StringComparison.Ordinal))
                    {
                        Volatile.Write(ref grblEmergencyStopStarted, true);
                    }
                };

                using var vm = MainViewModelTestHarness.CreateMachineControlViewModel(
                    () => doc,
                    () => machine,
                    settings,
                    store,
                    dialogs,
                    generateToolpath: null,
                    grbl: grbl);

                await vm.ToggleConnectCommand.ExecuteAsync(null);
                Assert.True(vm.IsConnected);

                var frameTask = vm.RunFrameCommand.ExecuteAsync(null);
                await streamStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

                Assert.True(vm.IsJobRunning);
                Assert.Equal("Framing...", vm.JobProgressText);

                await vm.EmergencyStopCommand.ExecuteAsync(null);
                await streamCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await frameTask;

                Assert.True(Volatile.Read(ref cancelledBeforeGrblEmergencyStop));
                Assert.False(vm.IsJobRunning);
                Assert.Equal("E-STOP", vm.JobProgressText);
                Assert.Equal(0, dialogs.ErrorCalls);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        });
    }

    private sealed class BlockingFrameTransport : IGrblTransport
    {
        private readonly TaskCompletionSource _streamStarted;
        private readonly TaskCompletionSource _streamCancelled;
        private readonly Action _onStreamCancelled;
        private int _blockedFirstLine;

        public BlockingFrameTransport(
            TaskCompletionSource streamStarted,
            TaskCompletionSource streamCancelled,
            Action onStreamCancelled)
        {
            _streamStarted = streamStarted;
            _streamCancelled = streamCancelled;
            _onStreamCancelled = onStreamCancelled;
        }

        public bool IsConnected { get; private set; }
        public string PortName { get; private set; } = string.Empty;

        public event Action<string>? LineReceived
        {
            add { }
            remove { }
        }

        public event Action<string>? ErrorOccurred
        {
            add { }
            remove { }
        }

        public Task ConnectAsync(string port, int baudRate, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            IsConnected = true;
            PortName = port;
            return Task.CompletedTask;
        }

        public Task DisconnectAsync()
        {
            IsConnected = false;
            PortName = string.Empty;
            return Task.CompletedTask;
        }

        public async Task SendLineAsync(string line, CancellationToken ct = default)
        {
            if (Interlocked.Exchange(ref _blockedFirstLine, 1) != 0)
            {
                return;
            }

            _streamStarted.TrySetResult();
            using var registration = ct.Register(() =>
            {
                _onStreamCancelled();
                _streamCancelled.TrySetResult();
            });
            await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
        }

        public void SendRealtimeByte(byte value)
        {
        }

        public void Dispose()
        {
            IsConnected = false;
        }
    }

    [Fact]
    public Task MachineControlViewModel_RunFrameAsync_ToolpathLimitExceededLogsWarningResetsStateAndShowsError()
    {
        return RunOnStaThreadAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeFrameLimitTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var doc = LaserDocument.CreateDefault();
                var machine = new MachineProfile { HomeBeforeStart = false };
                var store = new JsonStore(tempDir);
                var settings = store.LoadSettings();
                var dialogs = new RecordingDialogService();
                const string limitMessage = "Toolpath exceeded maximum move count.";

                using var vm = MainViewModelTestHarness.CreateMachineControlViewModel(
                    () => doc,
                    () => machine,
                    settings,
                    store,
                    dialogs,
                    generateToolpath: (_, _, _) => throw new ToolpathLimitExceededException("MaxTotalMovesPerJob", limitMessage));

                await vm.ToggleConnectCommand.ExecuteAsync(null);
                Assert.True(vm.IsConnected);

                await vm.RunFrameCommand.ExecuteAsync(null);

                Assert.False(vm.IsJobRunning);
                Assert.Equal("Ready", vm.JobProgressText);
                Assert.Equal(1, dialogs.ErrorCalls);
                Assert.Equal("Toolpath Limit Exceeded", dialogs.LastErrorTitle);
                Assert.Equal(limitMessage, dialogs.LastErrorMessage);
                Assert.Contains($"[WARN] Frame blocked: {limitMessage}", vm.ConsoleLines);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        });
    }

    [Fact]
    public Task MachineControlViewModel_StartJobAsync_ToolpathLimitExceededLogsWarningResetsStateAndShowsError()
    {
        return RunOnStaThreadAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeJobLimitTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var doc = LaserDocument.CreateDefault();
                var machine = new MachineProfile { HomeBeforeStart = false };
                var store = new JsonStore(tempDir);
                var settings = store.LoadSettings();
                var dialogs = new RecordingDialogService();
                const string limitMessage = "Toolpath exceeded maximum move count.";

                using var vm = MainViewModelTestHarness.CreateMachineControlViewModel(
                    () => doc,
                    () => machine,
                    settings,
                    store,
                    dialogs,
                    generateToolpath: (_, _, _) => throw new ToolpathLimitExceededException("MaxTotalMovesPerJob", limitMessage));

                await vm.ToggleConnectCommand.ExecuteAsync(null);
                Assert.True(vm.IsConnected);

                vm.IsJobPaused = true;
                vm.JobProgressPercent = 42;

                await vm.StartJobCommand.ExecuteAsync(null);

                Assert.False(vm.IsJobRunning);
                Assert.False(vm.IsJobPaused);
                Assert.Equal(0, vm.JobProgressPercent);
                Assert.Equal("Ready", vm.JobProgressText);
                Assert.Equal(1, dialogs.ErrorCalls);
                Assert.Equal("Toolpath Limit Exceeded", dialogs.LastErrorTitle);
                Assert.Equal(limitMessage, dialogs.LastErrorMessage);
                Assert.Contains($"[WARN] Job blocked: {limitMessage}", vm.ConsoleLines);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        });
    }

    [Fact]
    public Task MainViewModel_OpenProjectCommand_RunsOffCallerThreadBlocksReEntryAndPreservesStateOnError()
    {
        return RunOnStaThreadAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeAsyncOpenTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                var savedDoc = LaserDocument.CreateDefault();
                savedDoc.Shapes.Add(new RectangleShape
                {
                    Name = "LoadedRect",
                    LayerId = savedDoc.Layers[0].Id,
                    LocalWidth = 30,
                    LocalHeight = 15
                });
                string projectPath = Path.Combine(tempDir, "valid.bsproj");
                await File.WriteAllTextAsync(projectPath, savedDoc.SerializeToJson());

                var store = new JsonStore(tempDir);
                var dialogs = new RecordingDialogService { OpenPathToReturn = projectPath };
                int workerThreadId = -1;
                bool workerWasThreadPoolThread = false;
                int deserializeCount = 0;

                using var vm = MainViewModelTestHarness.CreateMainViewModel(
                    dialogs,
                    store,
                    new StubUpdateService(),
                    generateToolpath: null,
                    deserializeProject: json =>
                    {
                        Volatile.Write(ref workerThreadId, Environment.CurrentManagedThreadId);
                        Volatile.Write(ref workerWasThreadPoolThread, Thread.CurrentThread.IsThreadPoolThread);
                        Interlocked.Increment(ref deserializeCount);
                        started.TrySetResult();
                        release.Task.GetAwaiter().GetResult();
                        return LaserDocument.DeserializeFromJson(json);
                    });

                int callerThreadId = Environment.CurrentManagedThreadId;
                Assert.False(Thread.CurrentThread.IsThreadPoolThread);

                var openTask = vm.OpenProjectCommand.ExecuteAsync(null);
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

                Assert.Equal(callerThreadId, Environment.CurrentManagedThreadId);
                Assert.True(vm.IsFileOperationBusy);
                Assert.False(vm.NewProjectCommand.CanExecute(null));
                Assert.False(vm.OpenProjectCommand.CanExecute(null));
                Assert.False(vm.SaveProjectCommand.CanExecute(null));
                Assert.False(vm.SaveProjectAsCommand.CanExecute(null));
                Assert.False(vm.ImportFileCommand.CanExecute(null));
                Assert.NotEqual(callerThreadId, Volatile.Read(ref workerThreadId));
                Assert.True(Volatile.Read(ref workerWasThreadPoolThread));

                // Re-entrant calls to all file commands must be ignored while busy
                vm.NewProjectCommand.Execute(null);
                await vm.OpenProjectCommand.ExecuteAsync(null);
                await vm.SaveProjectCommand.ExecuteAsync(null);
                await vm.SaveProjectAsCommand.ExecuteAsync(null);
                await vm.ImportFileCommand.ExecuteAsync(null);
                Assert.Equal(1, dialogs.OpenCalls);
                Assert.Equal(0, dialogs.SaveCalls);
                Assert.Equal(1, Volatile.Read(ref deserializeCount));

                release.TrySetResult();
                await openTask;

                Assert.Equal(callerThreadId, Environment.CurrentManagedThreadId);
                Assert.False(vm.IsFileOperationBusy);
                Assert.True(vm.NewProjectCommand.CanExecute(null));
                Assert.True(vm.OpenProjectCommand.CanExecute(null));
                Assert.True(vm.SaveProjectCommand.CanExecute(null));
                Assert.True(vm.SaveProjectAsCommand.CanExecute(null));
                Assert.True(vm.ImportFileCommand.CanExecute(null));
                Assert.Equal(projectPath, vm.CurrentProjectPath);
                Assert.Equal("BeamScribe - valid.bsproj", vm.WindowTitle);
                var loadedShape = Assert.Single(vm.Document.Shapes);
                Assert.Equal("LoadedRect", loadedShape.Name);

                // Error during open leaves Document, UndoRedo, CurrentProjectPath, and WindowTitle unchanged
                vm.UndoRedo.PushCheckpoint("BeforeBadOpen", vm.Document);
                string badPath = Path.Combine(tempDir, "corrupt.bsproj");
                await File.WriteAllTextAsync(badPath, "{ invalid json");
                dialogs.OpenPathToReturn = badPath;

                await vm.OpenProjectCommand.ExecuteAsync(null);

                Assert.False(vm.IsFileOperationBusy);
                Assert.Equal(1, dialogs.ErrorCalls);
                Assert.Equal(callerThreadId, dialogs.LastErrorThreadId);
                Assert.Equal(projectPath, vm.CurrentProjectPath);
                Assert.Equal("BeamScribe - valid.bsproj *", vm.WindowTitle);
                Assert.True(vm.IsDirty);
                Assert.True(vm.UndoRedo.CanUndo);
                Assert.Equal("LoadedRect", Assert.Single(vm.Document.Shapes).Name);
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
    public Task MainViewModel_SaveProjectCommands_UseSnapshotIsolationRunOffThreadAndPreserveStateOnError()
    {
        return RunOnStaThreadAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeAsyncSaveTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                string savePath = Path.Combine(tempDir, "saved.bsproj");
                var store = new JsonStore(tempDir);
                var dialogs = new RecordingDialogService { SavePathToReturn = savePath };
                int workerThreadId = -1;
                bool workerWasThreadPoolThread = false;
                bool failWrite = false;

                using var vm = MainViewModelTestHarness.CreateMainViewModel(
                    dialogs,
                    store,
                    new StubUpdateService(),
                    generateToolpath: null,
                    writeAllTextAsync: (path, content) =>
                    {
                        if (failWrite)
                        {
                            return Task.FromException(new IOException("Simulated write failure"));
                        }
                        return File.WriteAllTextAsync(path, content);
                    },
                    serializeProject: doc =>
                    {
                        Volatile.Write(ref workerThreadId, Environment.CurrentManagedThreadId);
                        Volatile.Write(ref workerWasThreadPoolThread, Thread.CurrentThread.IsThreadPoolThread);
                        started.TrySetResult();
                        release.Task.GetAwaiter().GetResult();
                        return doc.SerializeToJson();
                    });

                var originalShape = new RectangleShape
                {
                    Name = "OriginalShape",
                    LayerId = vm.Document.Layers[0].Id,
                    LocalWidth = 25,
                    LocalHeight = 25
                };
                vm.Document.Shapes.Add(originalShape);

                int callerThreadId = Environment.CurrentManagedThreadId;
                var saveTask = vm.SaveProjectCommand.ExecuteAsync(null);
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

                Assert.Equal(callerThreadId, Environment.CurrentManagedThreadId);
                Assert.True(vm.IsFileOperationBusy);
                Assert.False(vm.SaveProjectCommand.CanExecute(null));
                Assert.False(vm.SaveProjectAsCommand.CanExecute(null));
                Assert.NotEqual(callerThreadId, Volatile.Read(ref workerThreadId));
                Assert.True(Volatile.Read(ref workerWasThreadPoolThread));

                // Mutate live Document while serialization is paused; snapshot must stay isolated
                originalShape.Name = "MutatedWhileSaving";
                vm.Document.Shapes.Add(new RectangleShape
                {
                    Name = "AddedWhileSaving",
                    LayerId = vm.Document.Layers[0].Id,
                    LocalWidth = 10,
                    LocalHeight = 10
                });

                // Re-entrant save call while busy must be ignored
                await vm.SaveProjectAsCommand.ExecuteAsync(null);
                Assert.Equal(1, dialogs.SaveCalls);

                release.TrySetResult();
                await saveTask;

                Assert.Equal(callerThreadId, Environment.CurrentManagedThreadId);
                Assert.False(vm.IsFileOperationBusy);
                Assert.Equal(savePath, vm.CurrentProjectPath);
                Assert.Equal("BeamScribe - saved.bsproj", vm.WindowTitle);
                Assert.True(File.Exists(savePath));

                var persistedDoc = LaserDocument.DeserializeFromJson(await File.ReadAllTextAsync(savePath));
                var persistedShape = Assert.Single(persistedDoc.Shapes);
                Assert.Equal("OriginalShape", persistedShape.Name);

                // I/O failure on Save As leaves CurrentProjectPath and WindowTitle unchanged and reports error
                failWrite = true;
                string failedPath = Path.Combine(tempDir, "failed.bsproj");
                dialogs.SavePathToReturn = failedPath;
                await vm.SaveProjectAsCommand.ExecuteAsync(null);

                Assert.False(vm.IsFileOperationBusy);
                Assert.True(vm.SaveProjectCommand.CanExecute(null));
                Assert.Equal(1, dialogs.ErrorCalls);
                Assert.Equal(callerThreadId, dialogs.LastErrorThreadId);
                Assert.Equal(savePath, vm.CurrentProjectPath);
                Assert.Equal("BeamScribe - saved.bsproj", vm.WindowTitle);
                Assert.False(File.Exists(failedPath));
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
    public Task MainViewModel_ImportFileCommand_StagesClonedLayersOffThreadAndRespectsValidationCancel()
    {
        return RunOnStaThreadAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeAsyncImportTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                string svgPath = Path.Combine(tempDir, "sample.svg");
                await File.WriteAllTextAsync(
                    svgPath,
                    """
                    <svg xmlns="http://www.w3.org/2000/svg" width="100mm" height="100mm" viewBox="0 0 100 100">
                      <rect x="10" y="10" width="40" height="20" stroke="#000000" fill="none" />
                    </svg>
                    """);

                string dxfPath = Path.Combine(tempDir, "sample.dxf");
                await File.WriteAllTextAsync(
                    dxfPath,
                    """
                    0
                    SECTION
                    2
                    ENTITIES
                    0
                    LINE
                    8
                    0
                    10
                    0.0
                    20
                    0.0
                    11
                    50.0
                    21
                    0.0
                    0
                    ENDSEC
                    0
                    EOF
                    """);

                var store = new JsonStore(tempDir);
                var dialogs = new RecordingDialogService
                {
                    OpenPathToReturn = svgPath,
                    ValidationDialogResult = false
                };

                var realSvg = new SvgImporter();
                var realDxf = new DxfImporter();
                int svgWorkerThreadId = -1;
                bool svgWorkerWasThreadPool = false;
                int dxfWorkerThreadId = -1;
                bool dxfWorkerWasThreadPool = false;
                LaserLayer? stagedLayerRef = null;
                string? stagedLayerNameAfterLiveMutation = null;

                using var vm = MainViewModelTestHarness.CreateMainViewModel(
                    dialogs,
                    store,
                    new StubUpdateService(),
                    generateToolpath: null,
                    importDxf: (path, stagingDoc, options) =>
                    {
                        Volatile.Write(ref dxfWorkerThreadId, Environment.CurrentManagedThreadId);
                        Volatile.Write(ref dxfWorkerWasThreadPool, Thread.CurrentThread.IsThreadPoolThread);
                        return realDxf.ImportFile(path, stagingDoc, options);
                    },
                    importSvg: (path, stagingDoc, options) =>
                    {
                        Volatile.Write(ref svgWorkerThreadId, Environment.CurrentManagedThreadId);
                        Volatile.Write(ref svgWorkerWasThreadPool, Thread.CurrentThread.IsThreadPoolThread);
                        stagedLayerRef = stagingDoc.Layers[0];
                        started.TrySetResult();
                        release.Task.GetAwaiter().GetResult();
                        stagedLayerNameAfterLiveMutation = stagingDoc.Layers[0].Name;
                        var result = realSvg.ImportFile(path, stagingDoc, options);
                        result.AddIssue(new ImportIssue(
                            ImportIssueSeverity.Warning,
                            "TEST_WARN",
                            "Test warning",
                            "Triggers validation dialog.",
                            "Confirm to proceed."));
                        return result;
                    });

                int callerThreadId = Environment.CurrentManagedThreadId;
                LaserLayer liveLayer = vm.Document.Layers[0];
                string originalLayerName = liveLayer.Name;

                var importTask = vm.ImportFileCommand.ExecuteAsync(null);
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

                Assert.Equal(callerThreadId, Environment.CurrentManagedThreadId);
                Assert.True(vm.IsFileOperationBusy);
                Assert.False(vm.ImportFileCommand.CanExecute(null));
                Assert.False(vm.OpenProjectCommand.CanExecute(null));
                Assert.NotEqual(callerThreadId, Volatile.Read(ref svgWorkerThreadId));
                Assert.True(Volatile.Read(ref svgWorkerWasThreadPool));

                // Mutate live layer while import runs off-thread; staged layer must be an isolated clone
                liveLayer.Name = "MutatedLiveLayer";
                // Tracked layer edits push a pre-edit undo checkpoint; clear it so the assertion below
                // isolates whether the canceled import itself leaves UndoRedo untouched.
                Assert.True(vm.UndoRedo.CanUndo);
                vm.UndoRedo.Clear();

                // Re-entrant import call while busy must be ignored
                await vm.ImportFileCommand.ExecuteAsync(null);
                Assert.Equal(1, dialogs.OpenCalls);

                release.TrySetResult();
                await importTask;

                Assert.NotNull(stagedLayerRef);
                Assert.NotSame(liveLayer, stagedLayerRef);
                Assert.Equal(liveLayer.Id, stagedLayerRef.Id);
                Assert.Equal(originalLayerName, stagedLayerNameAfterLiveMutation);
                Assert.False(vm.IsFileOperationBusy);
                Assert.Equal(1, dialogs.ValidationDialogCalls);
                Assert.Equal(callerThreadId, dialogs.LastValidationDialogThreadId);
                // Canceled validation leaves Document and UndoRedo untouched
                Assert.Empty(vm.Document.Shapes);
                Assert.False(vm.UndoRedo.CanUndo);

                // Confirming SVG import commits in a single undo checkpoint
                dialogs.ValidationDialogResult = true;
                started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                release.TrySetResult();

                await vm.ImportFileCommand.ExecuteAsync(null);
                Assert.False(vm.IsFileOperationBusy);
                Assert.Single(vm.Document.Shapes);
                Assert.True(vm.UndoRedo.CanUndo);

                // DXF import also executes off the UI thread
                dialogs.OpenPathToReturn = dxfPath;
                await vm.ImportFileCommand.ExecuteAsync(null);

                Assert.False(vm.IsFileOperationBusy);
                Assert.NotEqual(callerThreadId, Volatile.Read(ref dxfWorkerThreadId));
                Assert.True(Volatile.Read(ref dxfWorkerWasThreadPool));
                Assert.Equal(2, vm.Document.Shapes.Count);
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
    public Task GCodePreviewViewModel_ExportGCodeCommand_WritesAsynchronouslyBlocksReEntryAndHandlesErrors()
    {
        return RunOnStaThreadAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeAsyncPreviewExportTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                string outPath = Path.Combine(tempDir, "preview.gcode");
                var dialogs = new RecordingDialogService { SavePathToReturn = outPath };
                IReadOnlyList<string> lines = ["G21", "G90", "G0 X0 Y0", "M2"];
                int writeCalls = 0;
                bool failWrite = false;

                var vm = new GCodePreviewViewModel(
                    new ToolpathJob(),
                    new MachineProfile(),
                    Array.Empty<LaserLayer>(),
                    lines,
                    dialogs,
                    writeAllLinesAsync: async (path, content) =>
                    {
                        Interlocked.Increment(ref writeCalls);
                        if (failWrite)
                        {
                            throw new IOException("Simulated preview export failure");
                        }
                        started.TrySetResult();
                        await release.Task;
                        await File.WriteAllLinesAsync(path, content);
                    });

                int callerThreadId = Environment.CurrentManagedThreadId;
                var exportTask = vm.ExportGCodeCommand.ExecuteAsync(null);
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

                Assert.Equal(callerThreadId, Environment.CurrentManagedThreadId);
                Assert.True(vm.IsExporting);
                Assert.False(vm.ExportGCodeCommand.CanExecute(null));

                // Re-entrant call while exporting must be ignored
                await vm.ExportGCodeCommand.ExecuteAsync(null);
                Assert.Equal(1, Volatile.Read(ref writeCalls));
                Assert.Equal(1, dialogs.SaveCalls);

                release.TrySetResult();
                await exportTask;

                Assert.Equal(callerThreadId, Environment.CurrentManagedThreadId);
                Assert.False(vm.IsExporting);
                Assert.True(vm.ExportGCodeCommand.CanExecute(null));
                Assert.True(File.Exists(outPath));
                Assert.Equal(lines, await File.ReadAllLinesAsync(outPath));

                // I/O error reports error on UI thread and clears IsExporting
                failWrite = true;
                await vm.ExportGCodeCommand.ExecuteAsync(null);

                Assert.False(vm.IsExporting);
                Assert.True(vm.ExportGCodeCommand.CanExecute(null));
                Assert.Equal(1, dialogs.ErrorCalls);
                Assert.Equal(callerThreadId, dialogs.LastErrorThreadId);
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
    public Task MainViewModel_LargeProjectSaveAndDenseSvgImport_KeepUiThreadResponsive()
    {
        return RunOnStaThreadAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeAsyncPerfTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string savePath = Path.Combine(tempDir, "large_project.bsproj");
                string svgPath = Path.Combine(tempDir, "dense.svg");

                var svgBuilder = new StringBuilder();
                svgBuilder.AppendLine("""<svg xmlns="http://www.w3.org/2000/svg" width="500mm" height="500mm" viewBox="0 0 500 500">""");
                for (int i = 0; i < 1000; i++)
                {
                    int x = (i % 50) * 8;
                    int y = (i / 50) * 8;
                    svgBuilder.AppendLine($"""  <rect x="{x}" y="{y}" width="5" height="5" stroke="#000000" fill="none" />""");
                }
                svgBuilder.AppendLine("</svg>");
                await File.WriteAllTextAsync(svgPath, svgBuilder.ToString());

                var store = new JsonStore(tempDir);
                var dialogs = new RecordingDialogService
                {
                    SavePathToReturn = savePath,
                    OpenPathToReturn = svgPath
                };

                var saveWorkerEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var saveAllowFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var importWorkerEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var importAllowFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var realSvg = new SvgImporter();
                try
                {
                    using var vm = MainViewModelTestHarness.CreateMainViewModel(
                        dialogs,
                        store,
                        new StubUpdateService(),
                        generateToolpath: null,
                        serializeProject: doc =>
                        {
                            saveWorkerEntered.TrySetResult();
                            saveAllowFinish.Task.GetAwaiter().GetResult();
                            return doc.SerializeToJson();
                        },
                        importSvg: (path, stagingDoc, options) =>
                        {
                            importWorkerEntered.TrySetResult();
                            importAllowFinish.Task.GetAwaiter().GetResult();
                            return realSvg.ImportFile(path, stagingDoc, options);
                        });

                    Guid layerId = vm.Document.Layers[0].Id;
                    for (int i = 0; i < 1000; i++)
                    {
                        vm.Document.Shapes.Add(new RectangleShape
                        {
                            Name = $"Rect_{i}",
                            LayerId = layerId,
                            LocalWidth = 10,
                            LocalHeight = 10,
                            Transform = Matrix2D.CreateTranslation((i % 50) * 12, (i / 50) * 12)
                        });
                    }

                    // Measure UI-thread responsiveness during large project save
                    var saveUiStopWatch = Stopwatch.StartNew();
                    var saveTask = vm.SaveProjectAsCommand.ExecuteAsync(null);
                    saveUiStopWatch.Stop();
                    await saveWorkerEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

                    // UI thread remains free to service posted callbacks while background serialization is blocked
                    bool uiCallbackRanDuringSave = false;
                    var uiPingDuringSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    SynchronizationContext.Current!.Post(_ =>
                    {
                        uiCallbackRanDuringSave = true;
                        uiPingDuringSave.TrySetResult();
                    }, null);
                    await uiPingDuringSave.Task.WaitAsync(TimeSpan.FromSeconds(2));
                    Assert.True(uiCallbackRanDuringSave);
                    Assert.False(saveTask.IsCompleted);

                    saveAllowFinish.TrySetResult();
                    await saveTask;
                    Assert.True(File.Exists(savePath));
                    Assert.True(saveUiStopWatch.Elapsed < TimeSpan.FromSeconds(2), $"UI thread blocked for {saveUiStopWatch.ElapsedMilliseconds} ms before yielding during save.");

                    // Measure UI-thread responsiveness during dense SVG import
                    var importUiStopWatch = Stopwatch.StartNew();
                    var importTask = vm.ImportFileCommand.ExecuteAsync(null);
                    importUiStopWatch.Stop();
                    await importWorkerEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

                    bool uiCallbackRanDuringImport = false;
                    var uiPingDuringImport = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    SynchronizationContext.Current!.Post(_ =>
                    {
                        uiCallbackRanDuringImport = true;
                        uiPingDuringImport.TrySetResult();
                    }, null);
                    await uiPingDuringImport.Task.WaitAsync(TimeSpan.FromSeconds(2));
                    Assert.True(uiCallbackRanDuringImport);
                    Assert.False(importTask.IsCompleted);

                    importAllowFinish.TrySetResult();
                    await importTask;
                    Assert.Equal(1001, vm.Document.Shapes.Count);
                    Assert.True(importUiStopWatch.Elapsed < TimeSpan.FromSeconds(2), $"UI thread blocked for {importUiStopWatch.ElapsedMilliseconds} ms before yielding during import.");
                }
                finally
                {
                    saveAllowFinish.TrySetResult();
                    importAllowFinish.TrySetResult();
                }
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        });
    }

    [Fact]
    public Task MainViewModel_OffsetSelectedCommand_RunsOffCallerThreadBlocksReEntryAndResetsStateOnError()
    {
        return RunOnStaThreadAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeAsyncOffsetTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                var store = new JsonStore(tempDir);
                var dialogs = new RecordingDialogService
                {
                    OffsetResultToReturn = new OffsetDialogResult(2.5, OffsetCornerStyle.Round),
                    GridArrayResultToReturn = new GridArrayDialogResult(2, 2, 5, 5)
                };

                int workerThreadId = -1;
                bool workerWasThreadPoolThread = false;
                int computeCount = 0;
                bool shouldThrow = false;
                ShapeItem? workerShapeRef = null;
                string? workerShapeNameAfterLiveMutation = null;

                using var vm = MainViewModelTestHarness.CreateMainViewModel(
                    dialogs,
                    store,
                    new StubUpdateService(),
                    generateToolpath: null,
                    computeOffsetShapes: (shapes, validLayerIds, defaultLayerId, offsetMm, cornerStyle, curveTol) =>
                    {
                        Volatile.Write(ref workerThreadId, Environment.CurrentManagedThreadId);
                        Volatile.Write(ref workerWasThreadPoolThread, Thread.CurrentThread.IsThreadPoolThread);
                        Interlocked.Increment(ref computeCount);
                        if (shouldThrow)
                        {
                            throw new InvalidOperationException("Simulated offset failure");
                        }

                        workerShapeRef = shapes[0];
                        started.TrySetResult();
                        release.Task.GetAwaiter().GetResult();
                        workerShapeNameAfterLiveMutation = shapes[0].Name;
                        return ShapeGeometryOperations.ComputeOffsetShapes(shapes, validLayerIds, defaultLayerId, offsetMm, cornerStyle, curveTol);
                    });

                var rect = new RectangleShape
                {
                    Name = "OriginalPlate",
                    LayerId = vm.Document.Layers[0].Id,
                    LocalWidth = 20,
                    LocalHeight = 20
                };
                vm.Document.Shapes.Add(rect);
                vm.UndoRedo.PushCheckpoint("Initial", vm.Document);
                vm.Selection.SelectSingle(rect.Id);

                int callerThreadId = Environment.CurrentManagedThreadId;
                Assert.False(Thread.CurrentThread.IsThreadPoolThread);

                var offsetTask = vm.OffsetSelectedCommand.ExecuteAsync(null);
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

                Assert.Equal(callerThreadId, Environment.CurrentManagedThreadId);
                Assert.True(vm.IsEditOperationBusy);
                Assert.False(vm.OffsetSelectedCommand.CanExecute(null));
                Assert.False(vm.GridArrayCommand.CanExecute(null));
                Assert.False(vm.NewProjectCommand.CanExecute(null));
                Assert.False(vm.OpenProjectCommand.CanExecute(null));
                Assert.False(vm.ImportFileCommand.CanExecute(null));
                Assert.False(vm.UndoCommand.CanExecute(null));
                Assert.False(vm.DeleteSelectedCommand.CanExecute(null));
                Assert.NotEqual(callerThreadId, Volatile.Read(ref workerThreadId));
                Assert.True(Volatile.Read(ref workerWasThreadPoolThread));

                // UI thread remains responsive while background offset compute is in flight
                bool uiCallbackRan = false;
                var uiPing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                SynchronizationContext.Current!.Post(_ =>
                {
                    uiCallbackRan = true;
                    uiPing.TrySetResult();
                }, null);
                await uiPing.Task.WaitAsync(TimeSpan.FromSeconds(2));
                Assert.True(uiCallbackRan);

                // Mutate live shape while compute is paused; cloned input must remain isolated
                rect.Name = "MutatedWhileOffsetting";

                // Re-entrant offset, grid array, and file commands must be ignored while busy
                await vm.OffsetSelectedCommand.ExecuteAsync(null);
                await vm.GridArrayCommand.ExecuteAsync(null);
                vm.NewProjectCommand.Execute(null);
                Assert.Equal(1, dialogs.OffsetDialogCalls);
                Assert.Equal(0, dialogs.GridArrayDialogCalls);
                Assert.Equal(1, Volatile.Read(ref computeCount));

                release.TrySetResult();
                await offsetTask;

                Assert.Equal(callerThreadId, Environment.CurrentManagedThreadId);
                Assert.False(vm.IsEditOperationBusy);
                Assert.True(vm.OffsetSelectedCommand.CanExecute(null));
                Assert.True(vm.GridArrayCommand.CanExecute(null));
                Assert.True(vm.NewProjectCommand.CanExecute(null));
                Assert.True(vm.UndoCommand.CanExecute(null));
                Assert.NotNull(workerShapeRef);
                Assert.NotSame(rect, workerShapeRef);
                Assert.Equal("OriginalPlate", workerShapeNameAfterLiveMutation);
                Assert.Equal(2, vm.Document.Shapes.Count);
                var createdId = Assert.Single(vm.Selection.SelectedIds);
                Assert.NotEqual(rect.Id, createdId);
                Assert.Equal("OriginalPlate (Offset)", vm.Document.Shapes[1].Name);

                // Unexpected error resets IsEditOperationBusy and reports error on UI thread without mutating Document
                shouldThrow = true;
                int shapeCountBeforeError = vm.Document.Shapes.Count;
                await vm.OffsetSelectedCommand.ExecuteAsync(null);

                Assert.False(vm.IsEditOperationBusy);
                Assert.True(vm.OffsetSelectedCommand.CanExecute(null));
                Assert.Equal(shapeCountBeforeError, vm.Document.Shapes.Count);
                Assert.Equal(1, dialogs.ErrorCalls);
                Assert.Equal(callerThreadId, dialogs.LastErrorThreadId);
                Assert.Equal("Offset Geometry Error", dialogs.LastErrorTitle);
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
    public Task MainViewModel_GridArrayCommand_RunsOffCallerThreadBlocksReEntryAndResetsStateOnError()
    {
        return RunOnStaThreadAsync(async () =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeAsyncGridArrayTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                var store = new JsonStore(tempDir);
                var dialogs = new RecordingDialogService
                {
                    GridArrayResultToReturn = new GridArrayDialogResult(2, 3, 5.0, 5.0),
                    OffsetResultToReturn = new OffsetDialogResult(2.0, OffsetCornerStyle.Round)
                };

                int workerThreadId = -1;
                bool workerWasThreadPoolThread = false;
                int computeCount = 0;
                bool shouldThrow = false;
                ShapeItem? workerShapeRef = null;
                string? workerShapeNameAfterLiveMutation = null;

                using var vm = MainViewModelTestHarness.CreateMainViewModel(
                    dialogs,
                    store,
                    new StubUpdateService(),
                    generateToolpath: null,
                    computeGridArray: (shapes, bounds, rows, cols, xGap, yGap) =>
                    {
                        Volatile.Write(ref workerThreadId, Environment.CurrentManagedThreadId);
                        Volatile.Write(ref workerWasThreadPoolThread, Thread.CurrentThread.IsThreadPoolThread);
                        Interlocked.Increment(ref computeCount);
                        if (shouldThrow)
                        {
                            throw new InvalidOperationException("Simulated grid array failure");
                        }

                        workerShapeRef = shapes[0];
                        started.TrySetResult();
                        release.Task.GetAwaiter().GetResult();
                        workerShapeNameAfterLiveMutation = shapes[0].Name;
                        return ShapeGeometryOperations.ComputeGridArray(shapes, bounds, rows, cols, xGap, yGap);
                    });

                var rect = new RectangleShape
                {
                    Name = "Tile",
                    LayerId = vm.Document.Layers[0].Id,
                    LocalWidth = 20,
                    LocalHeight = 10
                };
                vm.Document.Shapes.Add(rect);
                vm.Selection.SelectSingle(rect.Id);

                int callerThreadId = Environment.CurrentManagedThreadId;
                Assert.False(Thread.CurrentThread.IsThreadPoolThread);

                var gridTask = vm.GridArrayCommand.ExecuteAsync(null);
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

                Assert.Equal(callerThreadId, Environment.CurrentManagedThreadId);
                Assert.True(vm.IsEditOperationBusy);
                Assert.False(vm.GridArrayCommand.CanExecute(null));
                Assert.False(vm.OffsetSelectedCommand.CanExecute(null));
                Assert.False(vm.NewProjectCommand.CanExecute(null));
                Assert.False(vm.OpenProjectCommand.CanExecute(null));
                Assert.False(vm.ImportFileCommand.CanExecute(null));
                Assert.False(vm.DeleteSelectedCommand.CanExecute(null));
                Assert.NotEqual(callerThreadId, Volatile.Read(ref workerThreadId));
                Assert.True(Volatile.Read(ref workerWasThreadPoolThread));

                // UI thread remains responsive while background cloning is in flight
                bool uiCallbackRan = false;
                var uiPing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                SynchronizationContext.Current!.Post(_ =>
                {
                    uiCallbackRan = true;
                    uiPing.TrySetResult();
                }, null);
                await uiPing.Task.WaitAsync(TimeSpan.FromSeconds(2));
                Assert.True(uiCallbackRan);

                // Mutate live shape while compute is paused; cloned input must remain isolated
                rect.Name = "MutatedWhileCloning";

                // Re-entrant calls must be ignored while busy
                await vm.GridArrayCommand.ExecuteAsync(null);
                await vm.OffsetSelectedCommand.ExecuteAsync(null);
                vm.DeleteSelectedCommand.Execute(null);
                Assert.Equal(1, dialogs.GridArrayDialogCalls);
                Assert.Equal(0, dialogs.OffsetDialogCalls);
                Assert.Equal(1, Volatile.Read(ref computeCount));

                release.TrySetResult();
                await gridTask;

                Assert.Equal(callerThreadId, Environment.CurrentManagedThreadId);
                Assert.False(vm.IsEditOperationBusy);
                Assert.True(vm.GridArrayCommand.CanExecute(null));
                Assert.True(vm.OffsetSelectedCommand.CanExecute(null));
                Assert.True(vm.NewProjectCommand.CanExecute(null));
                Assert.True(vm.UndoCommand.CanExecute(null));
                Assert.NotNull(workerShapeRef);
                Assert.NotSame(rect, workerShapeRef);
                Assert.Equal("Tile", workerShapeNameAfterLiveMutation);
                Assert.Equal(6, vm.Document.Shapes.Count);
                Assert.Equal(6, vm.Selection.SelectedIds.Count);

                // Single undo removes all 5 grid array copies atomically
                vm.UndoCommand.Execute(null);
                Assert.Single(vm.Document.Shapes);
                Assert.False(vm.UndoCommand.CanExecute(null));

                // Unexpected error resets IsEditOperationBusy and reports error on UI thread
                vm.Selection.SelectSingle(vm.Document.Shapes[0].Id);
                shouldThrow = true;
                await vm.GridArrayCommand.ExecuteAsync(null);

                Assert.False(vm.IsEditOperationBusy);
                Assert.True(vm.GridArrayCommand.CanExecute(null));
                Assert.Single(vm.Document.Shapes);
                Assert.False(vm.UndoCommand.CanExecute(null));
                Assert.Equal(1, dialogs.ErrorCalls);
                Assert.Equal(callerThreadId, dialogs.LastErrorThreadId);
                Assert.Equal("Grid Array Error", dialogs.LastErrorTitle);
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
    public void MainViewModel_TogglingBusyFlags_RaisesCanExecuteChangedForAllGatedCommands()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeBusyNotifyTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var store = new JsonStore(tempDir);
            var dialogs = new RecordingDialogService();
            using var vm = MainViewModelTestHarness.CreateMainViewModel(dialogs, store, new StubUpdateService());

            var rect = new RectangleShape
            {
                Name = "BusyGateRect",
                LayerId = vm.Document.EnsureDefaultLayer().Id,
                LocalWidth = 20,
                LocalHeight = 10
            };
            vm.Document.Shapes.Add(rect);
            vm.UndoRedo.PushCheckpoint("First", vm.Document);
            vm.UndoRedo.PushCheckpoint("Second", vm.Document);
            Assert.True(vm.UndoRedo.Undo(vm.Document));
            vm.Selection.SelectSingle(vm.Document.Shapes[0].Id);

            Assert.True(vm.UndoRedo.CanUndo);
            Assert.True(vm.UndoRedo.CanRedo);

            (string Name, ICommand Command, object? Parameter)[] gatedCommands =
            [
                (nameof(vm.NewProjectCommand), vm.NewProjectCommand, null),
                (nameof(vm.OpenProjectCommand), vm.OpenProjectCommand, null),
                (nameof(vm.SaveProjectCommand), vm.SaveProjectCommand, null),
                (nameof(vm.SaveProjectAsCommand), vm.SaveProjectAsCommand, null),
                (nameof(vm.ImportFileCommand), vm.ImportFileCommand, null),
                (nameof(vm.UndoCommand), vm.UndoCommand, null),
                (nameof(vm.RedoCommand), vm.RedoCommand, null),
                (nameof(vm.DeleteSelectedCommand), vm.DeleteSelectedCommand, null),
                (nameof(vm.PasteCommand), vm.PasteCommand, null),
                (nameof(vm.DuplicateSelectedCommand), vm.DuplicateSelectedCommand, null),
                (nameof(vm.GroupSelectedCommand), vm.GroupSelectedCommand, null),
                (nameof(vm.UngroupSelectedCommand), vm.UngroupSelectedCommand, null),
                (nameof(vm.GridArrayCommand), vm.GridArrayCommand, null),
                (nameof(vm.OffsetSelectedCommand), vm.OffsetSelectedCommand, null),
                (nameof(vm.AlignLeftCommand), vm.AlignLeftCommand, null),
                (nameof(vm.AlignRightCommand), vm.AlignRightCommand, null),
                (nameof(vm.AlignCenterXCommand), vm.AlignCenterXCommand, null),
                (nameof(vm.AlignTopCommand), vm.AlignTopCommand, null),
                (nameof(vm.AlignBottomCommand), vm.AlignBottomCommand, null),
                (nameof(vm.AlignCenterYCommand), vm.AlignCenterYCommand, null),
                (nameof(vm.CenterOnBedCommand), vm.CenterOnBedCommand, null),
                (nameof(vm.FlipHorizontalCommand), vm.FlipHorizontalCommand, null),
                (nameof(vm.FlipVerticalCommand), vm.FlipVerticalCommand, null),
                (nameof(vm.NudgeCommand), vm.NudgeCommand, "L")
            ];

            var eventCounts = new Dictionary<string, int>(gatedCommands.Length);
            var lastObservedCanExecute = new Dictionary<string, bool>(gatedCommands.Length);
            foreach (var (name, command, parameter) in gatedCommands)
            {
                Assert.True(command.CanExecute(parameter), $"{name} should start enabled.");
                eventCounts[name] = 0;
                command.CanExecuteChanged += (_, _) =>
                {
                    eventCounts[name]++;
                    lastObservedCanExecute[name] = command.CanExecute(parameter);
                };
            }

            vm.IsFileOperationBusy = true;
            foreach (var (name, command, parameter) in gatedCommands)
            {
                Assert.Equal(1, eventCounts[name]);
                Assert.False(lastObservedCanExecute[name], $"{name} should observe CanExecute=false when IsFileOperationBusy becomes true.");
                Assert.False(command.CanExecute(parameter), $"{name} should be disabled while IsFileOperationBusy is true.");
            }

            vm.IsFileOperationBusy = false;
            foreach (var (name, command, parameter) in gatedCommands)
            {
                Assert.Equal(2, eventCounts[name]);
                Assert.True(lastObservedCanExecute[name], $"{name} should observe CanExecute=true when IsFileOperationBusy becomes false.");
                Assert.True(command.CanExecute(parameter), $"{name} should be enabled once IsFileOperationBusy is false.");
            }

            vm.IsEditOperationBusy = true;
            foreach (var (name, command, parameter) in gatedCommands)
            {
                Assert.Equal(3, eventCounts[name]);
                Assert.False(lastObservedCanExecute[name], $"{name} should observe CanExecute=false when IsEditOperationBusy becomes true.");
                Assert.False(command.CanExecute(parameter), $"{name} should be disabled while IsEditOperationBusy is true.");
            }

            vm.IsEditOperationBusy = false;
            foreach (var (name, command, parameter) in gatedCommands)
            {
                Assert.Equal(4, eventCounts[name]);
                Assert.True(lastObservedCanExecute[name], $"{name} should observe CanExecute=true when IsEditOperationBusy becomes false.");
                Assert.True(command.CanExecute(parameter), $"{name} should be enabled once IsEditOperationBusy is false.");
            }

            // Re-assigning the same value must not emit redundant CanExecuteChanged notifications
            vm.IsFileOperationBusy = false;
            vm.IsEditOperationBusy = false;
            foreach (var (name, _, _) in gatedCommands)
            {
                Assert.Equal(4, eventCounts[name]);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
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
