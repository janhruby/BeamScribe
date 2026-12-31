using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Controls;
using System.Xml.Linq;
using BeamScribe.App.Controls;
using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;

using BeamScribe.App.Tests.TestFakes;

namespace BeamScribe.App.Tests;

[Collection(WpfStaTestCollection.Name)]
public class OffsetFeatureTests
{
    private static readonly XNamespace WpfNs = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

    private sealed class StubDialogService : IDialogService
    {
        public OffsetDialogResult? NextOffsetResult { get; set; }
        public int ShowOffsetCalls { get; private set; }
        public List<(string Message, string Title)> InfoMessages { get; } = new();

        public void ShowInfo(string message, string title) => InfoMessages.Add((message, title));
        public void ShowError(string message, string title) { }
        public bool ConfirmInfo(string message, string title) => true;
        public bool ConfirmWarning(string message, string title) => true;
        public UnsavedChangesChoice ConfirmUnsavedChanges(string documentName, string actionDescription) => UnsavedChangesChoice.DontSave;
        public CustomGCodeImportChoice ConfirmImportedCustomGCode(IReadOnlyList<ImportedProfileCustomGCode> profilesWithCustomGCode) => CustomGCodeImportChoice.AcceptCustomGCode;
        public bool ShowPreBurnConfirmation(PreBurnSummary summary) => true;
        public string? OpenFile(string filter) => null;
        public string? SaveFile(string filter, string defaultExt, string fileName) => null;
        public TextDialogResult? ShowTextDialog() => null;
        public GridArrayDialogResult? ShowGridArrayDialog() => null;
        public OffsetDialogResult? ShowOffsetDialog()
        {
            ShowOffsetCalls++;
            return NextOffsetResult;
        }
        public void ShowPresetsDialog(LaserLayer? targetLayer, Action onApplied, Action? onBeforeApply = null) { }
        public MachineProfile? ShowMachineSettingsDialog(Guid? activeProfileId) => null;
        public void ShowGCodePreview(ToolpathJob job, MachineProfile machine, IEnumerable<LaserLayer> layers, IReadOnlyList<string> gcode) { }
        public bool ShowImportValidationDialog(string fileName, ImportResult result) => true;
        public void ShowAboutDialog(AboutDialogInfo info, Action? onCheckForUpdates = null) { }
    }

    private sealed class StubUpdateService : IAppUpdateService
    {
        public string CurrentVersion => "0.0.0-test";
        public bool IsInstalled => false;
        public string RepositoryUrl => "https://github.com/janhruby/BeamScribe";
        public Task<AppUpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new AppUpdateCheckResult(AppUpdateStatus.NotInstalled));
        public Task DownloadAndApplyUpdateAsync(Action<int>? progress = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private static (MainViewModel Vm, StubDialogService Dialogs, string TempDir) CreateMainViewModel()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"BeamScribe_OffsetTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var dialogs = new StubDialogService();
        var store = new JsonStore(tempDir);
        var vm = MainViewModelTestHarness.CreateMainViewModel(dialogs, store, new StubUpdateService());
        return (vm, dialogs, tempDir);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("0")]
    [InlineData("0.00001")]
    [InlineData("5001")]
    [InlineData("-5001")]
    public void OffsetDialogViewModel_InvalidInputs_FailValidation(string input)
    {
        var vm = new OffsetDialogViewModel { OffsetText = input };

        Assert.False(vm.TrySubmit());
        Assert.True(vm.HasValidationErrors);
        Assert.Equal(nameof(OffsetDialogViewModel.OffsetText), vm.FirstInvalidPropertyName);
        Assert.NotEmpty(vm.OffsetError);
        Assert.Equal(vm.OffsetError, vm.ValidationSummary);
    }

    [Theory]
    [InlineData("2.5", 2.5)]
    [InlineData("-1.25", -1.25)]
    [InlineData("3,75", 3.75)]
    [InlineData("5000", 5000)]
    [InlineData("-5000", -5000)]
    public void OffsetDialogViewModel_ValidInputs_PassValidationAndPreserveCornerStyle(string input, double expectedMm)
    {
        var vm = new OffsetDialogViewModel
        {
            OffsetText = "0",
            SelectedCornerStyle = OffsetCornerStyle.Miter
        };

        Assert.False(vm.TrySubmit());
        Assert.True(vm.HasValidationErrors);

        vm.OffsetText = input;
        Assert.False(vm.HasValidationErrors);
        Assert.Equal(string.Empty, vm.OffsetError);

        Assert.True(vm.TrySubmit());
        Assert.Equal(expectedMm, vm.OffsetMm, 4);
        Assert.Equal(OffsetCornerStyle.Miter, vm.SelectedCornerStyle);
    }

    [Fact]
    public void MainViewModel_OffsetSelectedCommand_CanExecuteReflectsClosedGeometrySelection()
    {
        var (vm, _, tempDir) = CreateMainViewModel();
        try
        {
            Guid layerId = vm.Document.Layers[0].Id;
            var line = new LineShape { LayerId = layerId, X1 = 0, Y1 = 0, X2 = 20, Y2 = 0 };
            var openPath = new PathShape
            {
                LayerId = layerId,
                SubPaths = new List<Polyline2D>
                {
                    new(new[] { new Point2D(0, 0), new Point2D(10, 0), new Point2D(10, 10) }, isClosed: false)
                }
            };
            var rect = new RectangleShape { LayerId = layerId, LocalWidth = 20, LocalHeight = 10 };
            var ellipse = new EllipseShape { LayerId = layerId, LocalWidth = 15, LocalHeight = 15 };
            var closedPath = new PathShape
            {
                LayerId = layerId,
                SubPaths = new List<Polyline2D>
                {
                    new(new[] { new Point2D(0, 0), new Point2D(10, 0), new Point2D(10, 10) }, isClosed: true)
                }
            };
            var groupWithClosed = new GroupShape { LayerId = layerId, Children = new List<ShapeItem> { line, rect } };

            vm.Document.Shapes.AddRange(new ShapeItem[] { line, openPath, rect, ellipse, closedPath, groupWithClosed });

            int canExecuteChanges = 0;
            vm.OffsetSelectedCommand.CanExecuteChanged += (_, _) => canExecuteChanges++;

            Assert.False(vm.OffsetSelectedCommand.CanExecute(null));

            vm.Selection.SelectSingle(line.Id);
            Assert.False(vm.OffsetSelectedCommand.CanExecute(null));
            Assert.True(canExecuteChanges > 0);

            vm.Selection.SelectSingle(openPath.Id);
            Assert.False(vm.OffsetSelectedCommand.CanExecute(null));

            vm.Selection.SelectSingle(rect.Id);
            Assert.True(vm.OffsetSelectedCommand.CanExecute(null));

            vm.Selection.SelectSingle(ellipse.Id);
            Assert.True(vm.OffsetSelectedCommand.CanExecute(null));

            vm.Selection.SelectSingle(closedPath.Id);
            Assert.True(vm.OffsetSelectedCommand.CanExecute(null));

            vm.Selection.SelectSingle(groupWithClosed.Id);
            Assert.True(vm.OffsetSelectedCommand.CanExecute(null));

            vm.Selection.Clear();
            Assert.False(vm.OffsetSelectedCommand.CanExecute(null));
        }
        finally
        {
            vm.Dispose();
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task MainViewModel_OffsetSelectedCommand_HandlesCancelInflateDeflateUndoRedoAndCollapse()
    {
        var (vm, dialogs, tempDir) = CreateMainViewModel();
        try
        {
            var rect = new RectangleShape
            {
                Name = "Plate",
                LayerId = vm.Document.Layers[0].Id,
                LocalWidth = 20,
                LocalHeight = 20
            };
            vm.Document.Shapes.Add(rect);
            vm.Selection.SelectSingle(rect.Id);

            // Cancel leaves document and undo stack untouched
            dialogs.NextOffsetResult = null;
            await vm.OffsetSelectedCommand.ExecuteAsync(null);
            Assert.Equal(1, dialogs.ShowOffsetCalls);
            Assert.Single(vm.Document.Shapes);
            Assert.False(vm.UndoCommand.CanExecute(null));

            // Positive offset creates and selects inflated geometry
            dialogs.NextOffsetResult = new OffsetDialogResult(3.0, OffsetCornerStyle.Miter);
            await vm.OffsetSelectedCommand.ExecuteAsync(null);
            Assert.Equal(2, vm.Document.Shapes.Count);
            var inflatedId = Assert.Single(vm.Selection.SelectedIds);
            Assert.NotEqual(rect.Id, inflatedId);
            var inflated = vm.Document.Shapes.Single(s => s.Id == inflatedId);
            Assert.Equal(26.0, inflated.GetWorldBounds().Width, 2);
            Assert.True(vm.UndoCommand.CanExecute(null));

            // Undo & Redo
            vm.UndoCommand.Execute(null);
            Assert.Single(vm.Document.Shapes);
            Assert.True(vm.RedoCommand.CanExecute(null));

            vm.RedoCommand.Execute(null);
            Assert.Equal(2, vm.Document.Shapes.Count);

            // Negative offset deflates selected original rectangle
            vm.Selection.SelectSingle(rect.Id);
            dialogs.NextOffsetResult = new OffsetDialogResult(-2.0, OffsetCornerStyle.Round);
            await vm.OffsetSelectedCommand.ExecuteAsync(null);
            Assert.Equal(3, vm.Document.Shapes.Count);
            var deflatedId = Assert.Single(vm.Selection.SelectedIds);
            Assert.Equal(16.0, vm.Document.Shapes.Single(s => s.Id == deflatedId).GetWorldBounds().Width, 2);

            // Collapsing negative offset reports info and does not add a shape
            vm.Selection.SelectSingle(rect.Id);
            int shapeCountBefore = vm.Document.Shapes.Count;
            dialogs.NextOffsetResult = new OffsetDialogResult(-15.0, OffsetCornerStyle.Round);
            await vm.OffsetSelectedCommand.ExecuteAsync(null);
            Assert.Equal(shapeCountBefore, vm.Document.Shapes.Count);
            Assert.Single(dialogs.InfoMessages);
        }
        finally
        {
            vm.Dispose();
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void BuildShapeContextMenu_IncludesOffsetItemEnabledOnlyForClosedGeometry()
    {
        RunOnStaThread(() =>
        {
            var (vm, _, tempDir) = CreateMainViewModel();
            try
            {
                Guid layerId = vm.Document.Layers[0].Id;
                var line = new LineShape { LayerId = layerId, X1 = 0, Y1 = 0, X2 = 20, Y2 = 0 };
                var rect = new RectangleShape { LayerId = layerId, LocalWidth = 20, LocalHeight = 10 };
                vm.Document.Shapes.Add(line);
                vm.Document.Shapes.Add(rect);

                var canvas = new LaserCanvasControl();
                canvas.Bind(vm.Document, vm.ActiveMachine, layerId, vm.Selection);

                vm.Selection.SelectSingle(line.Id);
                var openMenu = MainWindow.BuildShapeContextMenu(vm, canvas);
                var openOffsetItem = openMenu.Items.OfType<MenuItem>().Single(m => (string)m.Header == "Offset...");
                Assert.Same(vm.OffsetSelectedCommand, openOffsetItem.Command);
                Assert.False(openOffsetItem.Command!.CanExecute(null));

                vm.Selection.SelectSingle(rect.Id);
                var closedMenu = MainWindow.BuildShapeContextMenu(vm, canvas);
                var closedOffsetItem = closedMenu.Items.OfType<MenuItem>().Single(m => (string)m.Header == "Offset...");
                Assert.Same(vm.OffsetSelectedCommand, closedOffsetItem.Command);
                Assert.True(closedOffsetItem.Command!.CanExecute(null));
            }
            finally
            {
                vm.Dispose();
                Directory.Delete(tempDir, recursive: true);
            }
        });
    }

    [Fact]
    public void MainWindow_LeftToolstripAndEditMenu_ExposeOffsetCommand()
    {
        var doc = XamlTestHelper.LoadShellAndMainWindowXaml();
        var root = doc.Root!;

        var offsetButton = root.Descendants(WpfNs + "Button")
            .SingleOrDefault(b => b.Attribute(XamlNs + "Name")?.Value == "OffsetToolButton");
        Assert.NotNull(offsetButton);
        Assert.Equal("{Binding OffsetSelectedCommand}", offsetButton!.Attribute("Command")?.Value);
        Assert.Equal("{StaticResource ToolStripActionButtonStyle}", offsetButton.Attribute("Style")?.Value);

        var offsetMenuItem = root.Descendants(WpfNs + "MenuItem")
            .SingleOrDefault(m => m.Attribute("Header")?.Value == "_Offset...");
        Assert.NotNull(offsetMenuItem);
        Assert.Equal("{Binding OffsetSelectedCommand}", offsetMenuItem!.Attribute("Command")?.Value);
    }

    private static string FindRepoFile(params string[] relativeSegments)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "BeamScribe.slnx")))
            {
                string path = Path.Combine(new[] { dir.FullName }.Concat(relativeSegments).ToArray());
                if (File.Exists(path))
                {
                    return path;
                }
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate repository file: {Path.Combine(relativeSegments)}");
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
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
