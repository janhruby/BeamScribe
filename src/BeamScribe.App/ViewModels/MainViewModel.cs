using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using BeamScribe.App.Controls;
using BeamScribe.App.Services;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeamScribe.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly JsonStore _store;
    private readonly IDialogService _dialogs;
    private readonly IAppUpdateService _updateService;
    private readonly SvgImporter _svgImporter = new();
    private readonly DxfImporter _dxfImporter = new();
    private readonly Func<LaserDocument, MachineProfile, CancellationToken, ToolpathJob> _generateToolpath;
    private readonly Func<string, Task<string>> _readAllTextAsync;
    private readonly Func<string, string, Task> _writeAllTextAsync;
    private readonly Func<string, IEnumerable<string>, Task> _writeAllLinesAsync;
    private readonly Func<LaserDocument, string> _serializeProject;
    private readonly Func<string, LaserDocument> _deserializeProject;
    private readonly Func<string, LaserDocument, ImportOptions, ImportResult> _importDxf;
    private readonly Func<string, LaserDocument, ImportOptions, ImportResult> _importSvg;
    private readonly Action<Uri> _openExternalUri;
    private readonly Func<IReadOnlyList<ShapeItem>, IReadOnlySet<Guid>, Guid, double, OffsetCornerStyle, double, List<ShapeItem>> _computeOffsetShapes;
    private readonly Func<IReadOnlyList<ShapeItem>, Rect2D, int, int, double, double, List<ShapeItem>> _computeGridArray;
    private readonly ToolpathOverlayCoordinator _overlayCoordinator;

    private LaserCanvasControl? _canvas;
    private List<ShapeItem> _clipboard = new();
    private string? _availableUpdateVersion;
    private string? _availableReleaseUrl;
    private bool _suppressDirtyTracking;

    public UndoRedoManager UndoRedo { get; } = new();
    public SelectionState Selection { get; } = new();
    public LaserDocument Document { get; private set; }
    public AppSettings Settings { get; }
    public MachineProfile ActiveMachine { get; private set; }

    public TransformBarViewModel TransformBar { get; }
    public LayersViewModel Layers { get; }
    public MachineControlViewModel Machine { get; }

    [ObservableProperty] public partial CanvasTool ActiveTool { get; set; }
    [ObservableProperty] public partial AnchorPoint JobAnchor { get; set; }
    [ObservableProperty] public partial OriginMode OriginMode { get; set; }

    [ObservableProperty] public partial bool SnapToGrid { get; set; }
    [ObservableProperty] public partial bool ShowGrid { get; set; }
    [ObservableProperty] public partial bool ShowToolpathOverlay { get; set; }
    [ObservableProperty] public partial bool AutoMapImportLayers { get; set; }
    [ObservableProperty] public partial bool CheckForUpdatesOnStartup { get; set; }
    [ObservableProperty] public partial bool IsUpdateBannerVisible { get; set; }
    [ObservableProperty] public partial string UpdateBannerMessage { get; set; }
    [ObservableProperty] public partial string UpdateBannerActionText { get; set; }
    [ObservableProperty] public partial double GridSpacingMm { get; set; }
    [ObservableProperty] public partial string CursorCoordsText { get; set; }
    [ObservableProperty] public partial string ZoomText { get; set; }
    [ObservableProperty] public partial string WindowTitle { get; set; }
    [ObservableProperty] public partial bool IsDirty { get; set; }
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckForUpdatesCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyBannerUpdateCommand))]
    public partial bool IsCheckingForUpdates { get; set; }
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckForUpdatesCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyBannerUpdateCommand))]
    public partial bool IsDownloadingUpdate { get; set; }
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportGCodeCommand))]
    [NotifyCanExecuteChangedFor(nameof(PreviewToolpathCommand))]
    public partial bool IsGeneratingToolpath { get; set; }
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NewProjectCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenProjectCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveProjectCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveProjectAsCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportFileCommand))]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand))]
    [NotifyCanExecuteChangedFor(nameof(RedoCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(PasteCommand))]
    [NotifyCanExecuteChangedFor(nameof(DuplicateSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(GroupSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(UngroupSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(GridArrayCommand))]
    [NotifyCanExecuteChangedFor(nameof(OffsetSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(AlignLeftCommand))]
    [NotifyCanExecuteChangedFor(nameof(AlignRightCommand))]
    [NotifyCanExecuteChangedFor(nameof(AlignCenterXCommand))]
    [NotifyCanExecuteChangedFor(nameof(AlignTopCommand))]
    [NotifyCanExecuteChangedFor(nameof(AlignBottomCommand))]
    [NotifyCanExecuteChangedFor(nameof(AlignCenterYCommand))]
    [NotifyCanExecuteChangedFor(nameof(CenterOnBedCommand))]
    [NotifyCanExecuteChangedFor(nameof(FlipHorizontalCommand))]
    [NotifyCanExecuteChangedFor(nameof(FlipVerticalCommand))]
    [NotifyCanExecuteChangedFor(nameof(NudgeCommand))]
    public partial bool IsFileOperationBusy { get; set; }
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NewProjectCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenProjectCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveProjectCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveProjectAsCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportFileCommand))]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand))]
    [NotifyCanExecuteChangedFor(nameof(RedoCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(PasteCommand))]
    [NotifyCanExecuteChangedFor(nameof(DuplicateSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(GroupSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(UngroupSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(GridArrayCommand))]
    [NotifyCanExecuteChangedFor(nameof(OffsetSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(AlignLeftCommand))]
    [NotifyCanExecuteChangedFor(nameof(AlignRightCommand))]
    [NotifyCanExecuteChangedFor(nameof(AlignCenterXCommand))]
    [NotifyCanExecuteChangedFor(nameof(AlignTopCommand))]
    [NotifyCanExecuteChangedFor(nameof(AlignBottomCommand))]
    [NotifyCanExecuteChangedFor(nameof(AlignCenterYCommand))]
    [NotifyCanExecuteChangedFor(nameof(CenterOnBedCommand))]
    [NotifyCanExecuteChangedFor(nameof(FlipHorizontalCommand))]
    [NotifyCanExecuteChangedFor(nameof(FlipVerticalCommand))]
    [NotifyCanExecuteChangedFor(nameof(NudgeCommand))]
    public partial bool IsEditOperationBusy { get; set; }

    public string? CurrentProjectPath { get; private set; }
    public Array OriginModes => Enum.GetValues<OriginMode>();

    public MainViewModel(
        IDialogService? dialogs = null,
        JsonStore? store = null,
        IAppUpdateService? updateService = null)
        : this(dialogs, store, updateService, generateToolpath: null)
    {
    }

    internal MainViewModel(
        IDialogService? dialogs,
        JsonStore? store,
        IAppUpdateService? updateService,
        Func<LaserDocument, MachineProfile, CancellationToken, ToolpathJob>? generateToolpath,
        Func<string, Task<string>>? readAllTextAsync = null,
        Func<string, string, Task>? writeAllTextAsync = null,
        Func<string, IEnumerable<string>, Task>? writeAllLinesAsync = null,
        Func<LaserDocument, string>? serializeProject = null,
        Func<string, LaserDocument>? deserializeProject = null,
        Func<string, LaserDocument, ImportOptions, ImportResult>? importDxf = null,
        Func<string, LaserDocument, ImportOptions, ImportResult>? importSvg = null,
        Action<Uri>? openExternalUri = null,
        Func<IReadOnlyList<ShapeItem>, IReadOnlySet<Guid>, Guid, double, OffsetCornerStyle, double, List<ShapeItem>>? computeOffsetShapes = null,
        Func<IReadOnlyList<ShapeItem>, Rect2D, int, int, double, double, List<ShapeItem>>? computeGridArray = null)
    {
        _store = store ?? new JsonStore();
        _dialogs = dialogs ?? new WpfDialogService();
        _updateService = updateService ?? new VelopackUpdateService();
        var defaultGenerator = new ToolpathGenerator();
        _generateToolpath = generateToolpath ?? defaultGenerator.Generate;
        _readAllTextAsync = readAllTextAsync ?? (path => File.ReadAllTextAsync(path));
        _writeAllTextAsync = writeAllTextAsync ?? ((path, content) => File.WriteAllTextAsync(path, content));
        _writeAllLinesAsync = writeAllLinesAsync ?? ((path, lines) => File.WriteAllLinesAsync(path, lines));
        _serializeProject = serializeProject ?? (doc => doc.SerializeToJson());
        _deserializeProject = deserializeProject ?? LaserDocument.DeserializeFromJson;
        _importDxf = importDxf ?? ((path, doc, options) => _dxfImporter.ImportFile(path, doc, options));
        _importSvg = importSvg ?? ((path, doc, options) => _svgImporter.ImportFile(path, doc, options));
        _openExternalUri = openExternalUri ?? LaunchExternalUri;
        _computeOffsetShapes = computeOffsetShapes ?? DocumentEditor.ComputeOffsetShapes;
        _computeGridArray = computeGridArray ?? DocumentEditor.ComputeGridArray;
        _overlayCoordinator = new ToolpathOverlayCoordinator(
            _generateToolpath,
            DispatchToUiThread,
            ApplyToolpathOverlay,
            OnToolpathOverlayLimitExceeded);

        Settings = _store.LoadSettings();
        var profiles = _store.LoadMachineProfiles();
        ActiveMachine = profiles.FirstOrDefault(p => p.Id == Settings.SelectedMachineProfileId)
                        ?? profiles.First();

        Document = LaserDocument.CreateDefault();
        Document.OriginMode = ActiveMachine.DefaultOriginMode;
        _suppressDirtyTracking = true;
        OriginMode = Document.OriginMode;
        JobAnchor = Document.JobAnchor;
        _suppressDirtyTracking = false;

        SnapToGrid = Settings.SnapToGrid;
        ShowGrid = Settings.ShowGrid;
        ShowToolpathOverlay = Settings.ShowToolpathOverlay;
        AutoMapImportLayers = Settings.AutoMapImportLayers;
        CheckForUpdatesOnStartup = Settings.CheckForUpdatesOnStartup;
        UpdateBannerMessage = string.Empty;
        UpdateBannerActionText = string.Empty;
        GridSpacingMm = Settings.GridSpacingMm;
        ActiveTool = CanvasTool.Select;
        CursorCoordsText = "X: 0.00  Y: 0.00 mm";
        ZoomText = "100%";
        IsDirty = false;
        WindowTitle = "BeamScribe - Untitled";

        TransformBar = new TransformBarViewModel(() => Document, Selection, UndoRedo, OnSubViewModelMutated);
        Layers = new LayersViewModel(() => Document, Selection, UndoRedo, _store, _dialogs, OnSubViewModelMutated);
        Machine = new MachineControlViewModel(() => Document, () => ActiveMachine, Settings, _store, _dialogs);

        Layers.ActiveLayerChanged += layer =>
        {
            if (_canvas != null && layer != null)
                _canvas.ActiveLayerId = layer.Id;
        };
        Machine.LaserHeadMoved += (pos, firing) =>
        {
            if (_canvas == null) return;
            Point2D? nextPos = (pos.HasValue || !Machine.IsConnected) ? pos : _canvas.LaserHeadPosMm;
            if (_canvas.LaserHeadPosMm == nextPos && _canvas.LaserIsFiring == firing)
            {
                return;
            }
            _canvas.LaserHeadPosMm = nextPos;
            _canvas.LaserIsFiring = firing;
            _canvas.InvalidateCanvas();
        };
        Selection.Changed += () =>
        {
            TransformBar.SyncFromSelection();
            OffsetSelectedCommand.NotifyCanExecuteChanged();
            _canvas?.InvalidateCanvas();
        };
        UndoRedo.HistoryChanged += OnUndoHistoryChanged;

        Layers.SyncFromDocument();

        foreach (var warn in _store.LoadWarnings)
        {
            Machine.AppendConsole($"[WARN] {warn}");
        }
    }

    public void AttachCanvas(LaserCanvasControl canvas)
    {
        _canvas = canvas;
        _canvas.SnapToGrid = SnapToGrid;
        _canvas.ShowGrid = ShowGrid;
        _canvas.GridSpacingMm = GridSpacingMm;
        _canvas.ShowToolpathOverlay = ShowToolpathOverlay;

        _canvas.AboutToMutateDocument += desc => UndoRedo.PushCheckpoint(desc, Document);
        _canvas.InteractiveTransformChanged += preview => TransformBar.SyncFromInteractivePreview(preview);
        _canvas.DocumentMutated += () =>
        {
            MarkDirty();
            TransformBar.SyncFromSelection();
            RebuildToolpathOverlayIfShown();
        };
        _canvas.CursorMovedMm += pt =>
            CursorCoordsText = string.Format(CultureInfo.InvariantCulture, "X: {0:0.00}  Y: {1:0.00} mm", pt.X, pt.Y);
        _canvas.ZoomChanged += pct =>
            ZoomText = string.Format(CultureInfo.InvariantCulture, "{0:0}%", pct);
        _canvas.TextToolRequested += OnTextToolRequested;
        _canvas.ToolCompleted += _ => ActiveTool = CanvasTool.Select;

        _canvas.Bind(Document, ActiveMachine, Layers.SelectedLayer?.Id ?? Document.EnsureDefaultLayer().Id, Selection);
    }

    partial void OnActiveToolChanged(CanvasTool value)
    {
        if (_canvas != null) _canvas.ActiveTool = value;
    }

    partial void OnSnapToGridChanged(bool value)
    {
        Settings.SnapToGrid = value;
        _store.SaveSettings(Settings);
        if (_canvas != null) _canvas.SnapToGrid = value;
    }

    partial void OnShowGridChanged(bool value)
    {
        Settings.ShowGrid = value;
        _store.SaveSettings(Settings);
        if (_canvas != null)
        {
            _canvas.ShowGrid = value;
            _canvas.InvalidateCanvas();
        }
    }

    partial void OnGridSpacingMmChanged(double value)
    {
        if (value <= 0) return;
        Settings.GridSpacingMm = value;
        _store.SaveSettings(Settings);
        if (_canvas != null)
        {
            _canvas.GridSpacingMm = value;
            _canvas.InvalidateCanvas();
        }
    }

    partial void OnShowToolpathOverlayChanged(bool value)
    {
        Settings.ShowToolpathOverlay = value;
        _store.SaveSettings(Settings);
        RebuildToolpathOverlayIfShown(reportLimitError: value);
    }

    partial void OnAutoMapImportLayersChanged(bool value)
    {
        Settings.AutoMapImportLayers = value;
        _store.SaveSettings(Settings);
    }

    partial void OnCheckForUpdatesOnStartupChanged(bool value)
    {
        Settings.CheckForUpdatesOnStartup = value;
        _store.SaveSettings(Settings);
    }

    partial void OnOriginModeChanged(OriginMode value)
    {
        if (Document.OriginMode == value) return;
        Document.OriginMode = value;
        MarkDirty();
    }

    partial void OnJobAnchorChanged(AnchorPoint value)
    {
        if (Document.JobAnchor == value) return;
        Document.JobAnchor = value;
        MarkDirty();
    }

    partial void OnIsDirtyChanged(bool value) => UpdateWindowTitle();

    public void MarkDocumentDirty() => MarkDirty();

    private void MarkDirty()
    {
        if (_suppressDirtyTracking) return;
        if (!IsDirty)
        {
            IsDirty = true;
        }
    }

    private void MarkClean()
    {
        if (IsDirty)
        {
            IsDirty = false;
        }
        else
        {
            UpdateWindowTitle();
        }
    }

    private void UpdateWindowTitle()
    {
        string baseTitle = string.IsNullOrEmpty(CurrentProjectPath)
            ? "BeamScribe - Untitled"
            : $"BeamScribe - {Path.GetFileName(CurrentProjectPath)}";
        WindowTitle = IsDirty ? $"{baseTitle} *" : baseTitle;
    }

    private void OnUndoHistoryChanged()
    {
        if (!_suppressDirtyTracking)
        {
            MarkDirty();
        }
        RefreshCanExecute();
    }

    private void OnSubViewModelMutated()
    {
        MarkDirty();
        RefreshCanvas();
    }

    public void RefreshCanvas()
    {
        _canvas?.Bind(Document, ActiveMachine, Layers.SelectedLayer?.Id ?? Document.EnsureDefaultLayer().Id, Selection);
        RebuildToolpathOverlayIfShown();
        TransformBar.SyncFromSelection();
        OffsetSelectedCommand.NotifyCanExecuteChanged();
    }

    internal Task? LastOverlayBuildTask => _overlayCoordinator.LastBuildTask;

    private void RebuildToolpathOverlayIfShown(bool reportLimitError = false)
    {
        if (_canvas == null) return;
        _canvas.ShowToolpathOverlay = ShowToolpathOverlay;
        if (!ShowToolpathOverlay)
        {
            _overlayCoordinator.Clear();
            return;
        }

        var docSnapshot = Document.Clone();
        var machineSnapshot = ActiveMachine.Clone();
        _overlayCoordinator.ScheduleRebuild(docSnapshot, machineSnapshot, reportLimitError);
    }

    private void ApplyToolpathOverlay(ToolpathJob? job)
    {
        if (_canvas == null) return;
        _canvas.ToolpathOverlay = job;
        _canvas.InvalidateCanvas();
    }

    private void OnToolpathOverlayLimitExceeded(ToolpathLimitExceededException ex, bool reportLimitError)
    {
        Machine.AppendConsole($"[WARN] Toolpath overlay skipped: {ex.Message}");
        if (reportLimitError)
        {
            _dialogs.ShowError(ex.Message, "Toolpath Limit Exceeded");
        }
    }

    private static void DispatchToUiThread(Action action)
    {
        var disp = Application.Current?.Dispatcher;
        if (disp != null && !disp.CheckAccess())
        {
            disp.BeginInvoke(action);
        }
        else
        {
            action();
        }
    }

    private void OnTextToolRequested(Point2D worldPt)
    {
        if (!CanExecuteEditOperation()) return;
        var result = _dialogs.ShowTextDialog();
        if (result == null) return;

        var layer = Layers.SelectedLayer ?? Document.EnsureDefaultLayer();
        var textShape = new TextShape
        {
            Name = $"Text: {result.Text}",
            LayerId = layer.Id,
            Text = result.Text,
            FontFamily = result.FontFamily,
            FontSizeMm = result.FontSizeMm,
            IsBold = result.IsBold,
            IsItalic = result.IsItalic,
            Transform = Matrix2D.CreateTranslation(worldPt.X, worldPt.Y)
        };

        UndoRedo.PushCheckpoint("Add Text", Document);
        Document.Shapes.Add(textShape);
        Selection.SelectSingle(textShape.Id);
        ActiveTool = CanvasTool.Select;
        RefreshCanvas();
    }

    // --- File & Import ---

    private bool CanExecuteFileOperation() => !IsFileOperationBusy && !IsEditOperationBusy;

    private bool CanExecuteEditOperation() => !IsEditOperationBusy && !IsFileOperationBusy;

    public async Task<bool> ConfirmCloseAsync()
    {
        if (!IsDirty)
        {
            return true;
        }

        if (!CanExecuteFileOperation())
        {
            return false;
        }

        IsFileOperationBusy = true;
        try
        {
            return await ConfirmUnsavedChangesAsync("closing BeamScribe");
        }
        finally
        {
            IsFileOperationBusy = false;
        }
    }

    private async Task<bool> ConfirmUnsavedChangesAsync(string actionDescription)
    {
        if (!IsDirty)
        {
            return true;
        }

        string docName = string.IsNullOrEmpty(CurrentProjectPath)
            ? "Untitled"
            : Path.GetFileName(CurrentProjectPath);

        return _dialogs.ConfirmUnsavedChanges(docName, actionDescription) switch
        {
            UnsavedChangesChoice.DontSave => true,
            UnsavedChangesChoice.Save => await TrySaveProjectInternalAsync(),
            _ => false
        };
    }

    [RelayCommand(CanExecute = nameof(CanExecuteFileOperation))]
    private async Task NewProjectAsync()
    {
        if (!CanExecuteFileOperation()) return;
        IsFileOperationBusy = true;
        try
        {
            if (!await ConfirmUnsavedChangesAsync("starting a new project"))
            {
                return;
            }

            _suppressDirtyTracking = true;
            try
            {
                Document = LaserDocument.CreateDefault();
                Document.OriginMode = ActiveMachine.DefaultOriginMode;
                OriginMode = Document.OriginMode;
                JobAnchor = Document.JobAnchor;
                CurrentProjectPath = null;
                UndoRedo.Clear();
                Selection.Clear();
                MarkClean();
                Layers.SyncFromDocument();
                RefreshCanvas();
                _canvas?.ZoomToFit();
            }
            finally
            {
                _suppressDirtyTracking = false;
            }
        }
        finally
        {
            IsFileOperationBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanExecuteFileOperation))]
    private async Task OpenProjectAsync()
    {
        if (!CanExecuteFileOperation()) return;
        IsFileOperationBusy = true;
        try
        {
            if (!await ConfirmUnsavedChangesAsync("opening another project"))
            {
                return;
            }

            string? path = _dialogs.OpenFile("BeamScribe Project (*.bsproj)|*.bsproj");
            if (path == null) return;

            const long maxProjectBytes = 50L * 1024 * 1024;
            long fileLength = await Task.Run(() => new FileInfo(path).Length);
            if (fileLength > maxProjectBytes)
            {
                throw new InvalidDataException($"Project file exceeds maximum supported size of {maxProjectBytes / (1024 * 1024)} MB.");
            }

            string json = await _readAllTextAsync(path);
            LaserDocument loadedDocument = await Task.Run(() => _deserializeProject(json));

            _suppressDirtyTracking = true;
            try
            {
                Document = loadedDocument;
                OriginMode = Document.OriginMode;
                JobAnchor = Document.JobAnchor;
                CurrentProjectPath = path;
                UndoRedo.Clear();
                Selection.Clear();
                MarkClean();
                Layers.SyncFromDocument();
                RefreshCanvas();
                _canvas?.ZoomToFit();
            }
            finally
            {
                _suppressDirtyTracking = false;
            }
        }
        catch (Exception ex)
        {
            _dialogs.ShowError($"Failed to open project:\n{ex.Message}", "Open Project Error");
        }
        finally
        {
            IsFileOperationBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanExecuteFileOperation))]
    private async Task SaveProjectAsync()
    {
        if (!CanExecuteFileOperation()) return;
        IsFileOperationBusy = true;
        try
        {
            await TrySaveProjectInternalAsync();
        }
        finally
        {
            IsFileOperationBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanExecuteFileOperation))]
    private async Task SaveProjectAsAsync()
    {
        if (!CanExecuteFileOperation()) return;
        IsFileOperationBusy = true;
        try
        {
            await TrySaveProjectAsInternalAsync();
        }
        finally
        {
            IsFileOperationBusy = false;
        }
    }

    private Task<bool> TrySaveProjectInternalAsync()
    {
        if (string.IsNullOrEmpty(CurrentProjectPath))
        {
            return TrySaveProjectAsInternalAsync();
        }

        return TrySaveDocumentSnapshotToPathAsync(CurrentProjectPath);
    }

    private async Task<bool> TrySaveProjectAsInternalAsync()
    {
        string? path = _dialogs.SaveFile("BeamScribe Project (*.bsproj)|*.bsproj", ".bsproj", "project.bsproj");
        if (path == null) return false;

        return await TrySaveDocumentSnapshotToPathAsync(path);
    }

    private async Task<bool> TrySaveDocumentSnapshotToPathAsync(string path)
    {
        try
        {
            LaserDocument snapshot = Document.Clone();
            string json = await Task.Run(() => _serializeProject(snapshot));
            await _writeAllTextAsync(path, json);
            CurrentProjectPath = path;
            MarkClean();
            return true;
        }
        catch (Exception ex)
        {
            _dialogs.ShowError($"Failed to save project:\n{ex.Message}", "Save Project Error");
            return false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanExecuteFileOperation))]
    private async Task ImportFileAsync()
    {
        if (!CanExecuteFileOperation()) return;
        IsFileOperationBusy = true;
        try
        {
            string? path = _dialogs.OpenFile("Vector Files (*.svg;*.dxf)|*.svg;*.dxf|SVG Files (*.svg)|*.svg|DXF Files (*.dxf)|*.dxf");
            if (path == null) return;

            var options = new ImportOptions
            {
                AutoMapLayers = Settings.AutoMapImportLayers,
                TargetLayerId = Layers.SelectedLayer?.Id,
                AutoJoinOpenPaths = Settings.AutoJoinDxfOpenPaths,
                CurveToleranceMm = ActiveMachine.CurveToleranceMm,
                PlaceAtOriginMm = new Point2D(10, 10),
                WorkAreaWidthMm = ActiveMachine.WorkAreaWidthMm,
                WorkAreaHeightMm = ActiveMachine.WorkAreaHeightMm
            };

            // Stage import with cloned layers so background parsing is isolated and canceling leaves Document and UndoRedo untouched.
            var stagingDoc = new LaserDocument
            {
                Layers = Document.Layers.Select(l => l.Clone()).ToList()
            };

            string fileName = Path.GetFileName(path);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            ImportResult res = ext switch
            {
                ".dxf" => await Task.Run(() => _importDxf(path, stagingDoc, options)),
                ".svg" => await Task.Run(() => _importSvg(path, stagingDoc, options)),
                _ => BuildUnsupportedFormatResult(ext)
            };

            if (!res.HasGeometry || res.HasIssues)
            {
                bool proceed = _dialogs.ShowImportValidationDialog(fileName, res);
                if (!proceed || !res.HasGeometry)
                {
                    Machine.AppendConsole(res.HasGeometry
                        ? $"Import canceled for {fileName}."
                        : $"Import blocked for {fileName}: no usable vector geometry.");
                    return;
                }
            }

            UndoRedo.PushCheckpoint("Import Vector", Document);
            foreach (var created in res.CreatedLayers)
            {
                if (Document.GetLayer(created.Id) == null)
                {
                    Document.Layers.Add(created);
                }
            }
            Document.Shapes.Add(res.RootGroup);
            Layers.SyncFromDocument();
            Selection.SelectSingle(res.RootGroup.Id);
            RefreshCanvas();

            if (res.HasIssues)
            {
                int errs = res.Issues.Count(i => i.Severity == ImportIssueSeverity.Error);
                int warns = res.Issues.Count(i => i.Severity == ImportIssueSeverity.Warning);
                Machine.AppendConsole($"Imported {fileName} with {errs} error(s), {warns} warning(s).");
            }
        }
        catch (Exception ex)
        {
            _dialogs.ShowError($"Failed to import file: {ex.Message}", "Import Error");
        }
        finally
        {
            IsFileOperationBusy = false;
        }
    }

    private static ImportResult BuildUnsupportedFormatResult(string ext)
    {
        var result = new ImportResult
        {
            Summary = new ImportSummary
            {
                FileFormat = string.IsNullOrWhiteSpace(ext) ? "UNKNOWN" : ext.TrimStart('.').ToUpperInvariant(),
                DetectedUnits = "Unknown"
            }
        };
        result.AddIssue(new ImportIssue(
            ImportIssueSeverity.Error,
            "UNSUPPORTED_FORMAT",
            $"Unsupported file extension '{ext}'",
            "BeamScribe imports vector SVG (.svg) and DXF (.dxf) files.",
            "Export your design as SVG (96 DPI, Convert text to curves) or ASCII DXF before importing."));
        return result;
    }

    private bool CanGenerateToolpath() => !IsGeneratingToolpath;

    private async Task RunToolpathGenerationAsync(
        bool skipEmitWhenEmpty,
        string limitWarningPrefix,
        Func<ToolpathJob, List<string>, LaserDocument, MachineProfile, Task> onCompleted)
    {
        if (IsGeneratingToolpath) return;
        IsGeneratingToolpath = true;
        try
        {
            var docSnapshot = Document.Clone();
            var machineSnapshot = ActiveMachine.Clone();
            var originMode = OriginMode;
            var jobAnchor = JobAnchor;

            (ToolpathJob Job, List<string> GCode) result;
            try
            {
                result = await Task.Run(() =>
                {
                    var job = _generateToolpath(docSnapshot, machineSnapshot, CancellationToken.None);
                    var gcode = !skipEmitWhenEmpty || job.Moves.Count > 0
                        ? GCodeEmitter.Emit(job, machineSnapshot, originMode, jobAnchor)
                        : new List<string>();
                    return (job, gcode);
                });
            }
            catch (ToolpathLimitExceededException ex)
            {
                Machine.AppendConsole($"[WARN] {limitWarningPrefix}: {ex.Message}");
                _dialogs.ShowError(ex.Message, "Toolpath Limit Exceeded");
                return;
            }

            await onCompleted(result.Job, result.GCode, docSnapshot, machineSnapshot);
        }
        finally
        {
            IsGeneratingToolpath = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanGenerateToolpath))]
    private Task ExportGCodeAsync()
    {
        return RunToolpathGenerationAsync(
            skipEmitWhenEmpty: true,
            limitWarningPrefix: "Export G-Code blocked",
            async (job, gcode, _, _) =>
            {
                if (job.Moves.Count == 0)
                {
                    _dialogs.ShowInfo("Nothing to export (no enabled shapes or layers).", "Export G-Code");
                    return;
                }

                string? path = _dialogs.SaveFile("G-Code Files (*.gcode;*.nc)|*.gcode;*.nc", ".gcode", "laser_job.gcode");
                if (path != null)
                {
                    try
                    {
                        await _writeAllLinesAsync(path, gcode);
                        Machine.AppendConsole($"Exported {gcode.Count} G-code lines to {path}");
                    }
                    catch (Exception ex)
                    {
                        _dialogs.ShowError($"Failed to export G-code:\n{ex.Message}", "Export G-Code Error");
                    }
                }
            });
    }

    // --- Edit & Arrange ---

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        if (!CanUndo()) return;
        if (!UndoRedo.Undo(Document)) return;
        Selection.Clear();
        Layers.SyncFromDocument();
        RefreshCanvas();
    }
    private bool CanUndo() => CanExecuteEditOperation() && UndoRedo.CanUndo;

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo()
    {
        if (!CanRedo()) return;
        if (!UndoRedo.Redo(Document)) return;
        Selection.Clear();
        Layers.SyncFromDocument();
        RefreshCanvas();
    }
    private bool CanRedo() => CanExecuteEditOperation() && UndoRedo.CanRedo;

    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))]
    private void DeleteSelected()
    {
        if (!CanExecuteEditOperation()) return;
        if (!DocumentEditor.DeleteShapes(Document, Selection.SelectedIds, UndoRedo)) return;
        Selection.Clear();
        RefreshCanvas();
    }

    [RelayCommand]
    private void CopySelected()
    {
        var selected = Selection.GetSelectedShapes(Document);
        if (selected.Count == 0) return;
        _clipboard = selected.Select(s => s.CloneWithNewIds()).ToList();
    }

    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))]
    private void Paste()
    {
        if (!CanExecuteEditOperation()) return;
        if (_clipboard.Count == 0) return;
        UndoRedo.PushCheckpoint("Paste", Document);
        var pastedIds = new List<Guid>(_clipboard.Count);
        foreach (var item in _clipboard)
        {
            var copy = item.CloneWithNewIds();
            copy.TranslateWorld(10, 10);
            Document.Shapes.Add(copy);
            pastedIds.Add(copy.Id);
        }
        Selection.SetSelection(pastedIds);
        RefreshCanvas();
    }

    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))]
    private void DuplicateSelected()
    {
        if (!CanExecuteEditOperation()) return;
        CopySelected();
        Paste();
    }

    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))]
    private void GroupSelected()
    {
        if (!CanExecuteEditOperation()) return;
        var group = DocumentEditor.GroupShapes(Document, Selection.SelectedIds, UndoRedo);
        if (group == null) return;
        Selection.SelectSingle(group.Id);
        RefreshCanvas();
    }

    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))]
    private void UngroupSelected()
    {
        if (!CanExecuteEditOperation()) return;
        var children = DocumentEditor.UngroupShapes(Document, Selection.SelectedIds, UndoRedo);
        if (children.Count == 0) return;
        Selection.SetSelection(children.Select(c => c.Id));
        RefreshCanvas();
    }

    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))]
    private async Task GridArrayAsync()
    {
        if (!CanExecuteEditOperation()) return;
        if (Selection.SelectedIds.Count == 0) return;

        IsEditOperationBusy = true;
        try
        {
            var dlg = _dialogs.ShowGridArrayDialog();
            if (dlg == null) return;

            var targetDocument = Document;
            var selectedShapes = DocumentEditor.GetSelectedShapes(targetDocument, Selection.SelectedIds);
            if (selectedShapes.Count == 0) return;

            var clonedSelection = selectedShapes.Select(s => s.CloneWithNewIds(preserveIds: true)).ToList();
            var selectionBounds = Rect2D.Empty;
            foreach (var shape in selectedShapes)
            {
                selectionBounds = selectionBounds.Union(shape.GetWorldBounds());
            }

            int rows = dlg.Rows;
            int columns = dlg.Columns;
            double xGapMm = dlg.XGapMm;
            double yGapMm = dlg.YGapMm;

            var created = await Task.Run(() =>
                _computeGridArray(clonedSelection, selectionBounds, rows, columns, xGapMm, yGapMm));

            if (!ReferenceEquals(Document, targetDocument) || created.Count == 0)
            {
                return;
            }

            UndoRedo.PushCheckpoint("Grid Array", targetDocument);
            targetDocument.Shapes.AddRange(created);
            Selection.AddRange(created.Select(c => c.Id));
            RefreshCanvas();
        }
        catch (Exception ex)
        {
            _dialogs.ShowError($"Failed to create grid array:\n{ex.Message}", "Grid Array Error");
        }
        finally
        {
            IsEditOperationBusy = false;
        }
    }

    private bool CanOffsetSelected() => CanExecuteEditOperation() && DocumentEditor.HasClosedGeometry(Document, Selection.SelectedIds);

    [RelayCommand(CanExecute = nameof(CanOffsetSelected))]
    private async Task OffsetSelectedAsync()
    {
        if (!CanOffsetSelected()) return;

        IsEditOperationBusy = true;
        try
        {
            var dlg = _dialogs.ShowOffsetDialog();
            if (dlg == null) return;

            var targetDocument = Document;
            var selectedShapes = DocumentEditor.GetSelectedShapes(targetDocument, Selection.SelectedIds);
            if (selectedShapes.Count == 0) return;

            var clonedSelection = selectedShapes.Select(s => s.CloneWithNewIds(preserveIds: true)).ToList();
            var validLayerIds = new HashSet<Guid>(targetDocument.Layers.Count);
            foreach (var layer in targetDocument.Layers)
            {
                validLayerIds.Add(layer.Id);
            }

            Guid defaultLayerId = targetDocument.EnsureDefaultLayer().Id;
            double offsetMm = dlg.OffsetMm;
            OffsetCornerStyle cornerStyle = dlg.CornerStyle;
            double curveToleranceMm = ActiveMachine.CurveToleranceMm;

            var created = await Task.Run(() =>
                _computeOffsetShapes(clonedSelection, validLayerIds, defaultLayerId, offsetMm, cornerStyle, curveToleranceMm));

            if (!ReferenceEquals(Document, targetDocument))
            {
                return;
            }

            if (created.Count == 0)
            {
                _dialogs.ShowInfo(
                    "The offset distance collapsed the selected geometry completely; no new shape was created.",
                    "Offset Geometry");
                return;
            }

            UndoRedo.PushCheckpoint("Offset", targetDocument);
            targetDocument.Shapes.AddRange(created);
            Selection.SetSelection(created.Select(s => s.Id));
            RefreshCanvas();
        }
        catch (Exception ex)
        {
            _dialogs.ShowError($"Failed to offset geometry:\n{ex.Message}", "Offset Geometry Error");
        }
        finally
        {
            IsEditOperationBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void AlignLeft() => Align(AlignMode.Left);
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void AlignRight() => Align(AlignMode.Right);
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void AlignCenterX() => Align(AlignMode.CenterX);
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void AlignTop() => Align(AlignMode.Top);
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void AlignBottom() => Align(AlignMode.Bottom);
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void AlignCenterY() => Align(AlignMode.CenterY);

    private void Align(AlignMode mode)
    {
        if (!CanExecuteEditOperation()) return;
        if (DocumentEditor.AlignShapes(Document, Selection.SelectedIds, mode, UndoRedo))
        {
            RefreshCanvas();
        }
    }

    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))]
    private void CenterOnBed()
    {
        if (!CanExecuteEditOperation()) return;
        if (DocumentEditor.CenterOnBed(Document, Selection.SelectedIds, ActiveMachine, UndoRedo))
        {
            RefreshCanvas();
        }
    }

    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))]
    private void FlipHorizontal()
    {
        if (!CanExecuteEditOperation()) return;
        if (DocumentEditor.FlipShapes(Document, Selection.SelectedIds, horizontal: true, UndoRedo))
        {
            RefreshCanvas();
        }
    }

    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))]
    private void FlipVertical()
    {
        if (!CanExecuteEditOperation()) return;
        if (DocumentEditor.FlipShapes(Document, Selection.SelectedIds, horizontal: false, UndoRedo))
        {
            RefreshCanvas();
        }
    }

    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))]
    private void Nudge(string direction)
    {
        if (!CanExecuteEditOperation()) return;
        double step = SnapToGrid && GridSpacingMm > 0 ? Math.Min(GridSpacingMm, 5.0) : 1.0;
        var (dx, dy) = direction switch
        {
            "L" => (-step, 0.0),
            "R" => (step, 0.0),
            "U" => (0.0, step),
            "D" => (0.0, -step),
            _ => (0.0, 0.0)
        };
        if (DocumentEditor.NudgeShapes(Document, Selection.SelectedIds, dx, dy, UndoRedo))
        {
            RefreshCanvas();
        }
    }

    [RelayCommand]
    private void ZoomToFit() => _canvas?.ZoomToFit();

    [RelayCommand]
    private void OpenMachineSettings()
    {
        var profile = _dialogs.ShowMachineSettingsDialog(_store, ActiveMachine.Id);
        if (profile == null) return;
        ActiveMachine = profile;
        Machine.ApplyMachineProfile(ActiveMachine);
        Settings.SelectedMachineProfileId = ActiveMachine.Id;
        _store.SaveSettings(Settings);
        RefreshCanvas();
        _canvas?.ZoomToFit();
    }

    [RelayCommand(CanExecute = nameof(CanGenerateToolpath))]
    private Task PreviewToolpathAsync()
    {
        return RunToolpathGenerationAsync(
            skipEmitWhenEmpty: false,
            limitWarningPrefix: "Toolpath preview blocked",
            (job, gcode, docSnapshot, machineSnapshot) =>
            {
                _dialogs.ShowGCodePreview(job, machineSnapshot, docSnapshot.Layers, gcode);
                return Task.CompletedTask;
            });
    }

    private bool CanCheckForUpdates() => !IsCheckingForUpdates && !IsDownloadingUpdate;

    private bool CanApplyBannerUpdate() => !IsDownloadingUpdate;

    [RelayCommand(CanExecute = nameof(CanCheckForUpdates))]
    private async Task CheckForUpdatesAsync()
    {
        IsCheckingForUpdates = true;
        try
        {
            var result = await _updateService.CheckForUpdatesAsync();
            switch (result.Status)
            {
                case AppUpdateStatus.NotInstalled:
                    _dialogs.ShowInfo(
                        $"BeamScribe v{_updateService.CurrentVersion} is running in development/uninstalled mode.\n\nAutomatic updates are available when installed via the Velopack Windows installer.",
                        "Updates Unavailable");
                    break;

                case AppUpdateStatus.UpToDate:
                    _dialogs.ShowInfo(
                        $"BeamScribe v{_updateService.CurrentVersion} is up to date.",
                        "No Updates Available");
                    break;

                case AppUpdateStatus.Error:
                    Machine.AppendConsole($"[WARN] Update check failed: {result.ErrorMessage}");
                    _dialogs.ShowError(
                        $"Unable to check for updates:\n{result.ErrorMessage}",
                        "Update Check Failed");
                    break;

                case AppUpdateStatus.UpdateAvailable:
                    if (!string.IsNullOrWhiteSpace(result.TargetVersion))
                    {
                        ShowUpdateBanner(result.TargetVersion, result.ReleaseUrl);
                    }

                    await ApplyAvailableUpdateAsync(result.TargetVersion, result.ReleaseUrl, confirmBeforeAction: true);
                    break;
            }
        }
        finally
        {
            IsCheckingForUpdates = false;
        }
    }

    public Task InitializeOnStartupAsync()
        => Task.WhenAll(
            Machine.TryAutoConnectOnStartupAsync(),
            CheckForUpdatesInBackgroundAsync());

    public async Task CheckForUpdatesInBackgroundAsync()
    {
        if (!CheckForUpdatesOnStartup || IsCheckingForUpdates || IsDownloadingUpdate)
        {
            return;
        }

        IsCheckingForUpdates = true;
        try
        {
            var result = await _updateService.CheckForUpdatesAsync();
            if (result.Status == AppUpdateStatus.UpdateAvailable &&
                !string.IsNullOrWhiteSpace(result.TargetVersion))
            {
                ShowUpdateBanner(result.TargetVersion, result.ReleaseUrl);
                Machine.AppendConsole($"[INFO] Update available: BeamScribe v{result.TargetVersion}");
            }
        }
        catch
        {
            // Startup check should fail silently when offline or unreachable
        }
        finally
        {
            IsCheckingForUpdates = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanApplyBannerUpdate))]
    private async Task ApplyBannerUpdateAsync()
    {
        await ApplyAvailableUpdateAsync(_availableUpdateVersion, _availableReleaseUrl, confirmBeforeAction: false);
    }

    private async Task ApplyAvailableUpdateAsync(string? targetVersion, string? releaseUrl, bool confirmBeforeAction)
    {
        if (_updateService.IsInstalled)
        {
            if (Machine.IsJobRunning || Machine.IsLaserFiring)
            {
                _dialogs.ShowInfo(
                    $"BeamScribe v{targetVersion} is available.\n\nPlease stop the active laser job before installing the update.",
                    "Update Available");
                return;
            }

            if (confirmBeforeAction && !_dialogs.ConfirmInfo(
                    $"BeamScribe v{targetVersion} is available (current: v{_updateService.CurrentVersion}).\n\nDownload and restart BeamScribe now to install?",
                    "Update Available"))
            {
                return;
            }

            await DownloadAndInstallUpdateAsync(targetVersion);
            return;
        }

        if (confirmBeforeAction && !_dialogs.ConfirmInfo(
                $"BeamScribe v{targetVersion} is available (current: v{_updateService.CurrentVersion}).\n\nOpen the GitHub Releases page to download it?",
                "Update Available"))
        {
            return;
        }

        OpenExternalUrl(releaseUrl ?? $"{_updateService.RepositoryUrl.TrimEnd('/')}/releases/latest");
    }

    [RelayCommand]
    private void DismissUpdateBanner() => IsUpdateBannerVisible = false;

    private void ShowUpdateBanner(string targetVersion, string? releaseUrl)
    {
        _availableUpdateVersion = targetVersion;
        _availableReleaseUrl = releaseUrl;
        UpdateBannerMessage = $"BeamScribe v{targetVersion} is available (current: v{_updateService.CurrentVersion}).";
        UpdateBannerActionText = _updateService.IsInstalled ? "Update & Restart" : "Download Release";
        IsUpdateBannerVisible = true;
    }

    private async Task DownloadAndInstallUpdateAsync(string? targetVersion)
    {
        IsDownloadingUpdate = true;
        UpdateBannerActionText = "Downloading...";
        Machine.AppendConsole($"[INFO] Downloading BeamScribe v{targetVersion}...");
        try
        {
            await _updateService.DownloadAndApplyUpdateAsync(pct =>
                Application.Current?.Dispatcher.BeginInvoke(() =>
                    UpdateBannerActionText = $"Downloading {pct}%..."));
        }
        catch (Exception ex)
        {
            UpdateBannerActionText = "Update & Restart";
            Machine.AppendConsole($"[WARN] Update download/install failed: {ex.Message}");
            _dialogs.ShowError(
                $"Failed to download or install update:\n{ex.Message}",
                "Update Failed");
        }
        finally
        {
            IsDownloadingUpdate = false;
        }
    }

    private void OpenExternalUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return;
        }

        try
        {
            _openExternalUri(uri);
        }
        catch (Exception ex)
        {
            Machine.AppendConsole($"[WARN] Could not open release page: {ex.Message}");
            _dialogs.ShowError($"Could not open link:\n{ex.Message}", "Open Link");
        }
    }

    private static void LaunchExternalUri(Uri uri)
    {
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri)
        {
            UseShellExecute = true
        });
    }

    [RelayCommand]
    private void ShowAbout()
    {
        var info = new AboutDialogInfo(
            _updateService.CurrentVersion,
            _updateService.RepositoryUrl,
            _updateService.IsInstalled);

        _dialogs.ShowAboutDialog(info, () =>
        {
            if (CheckForUpdatesCommand.CanExecute(null))
            {
                CheckForUpdatesCommand.Execute(null);
            }
        });
    }

    private void RefreshCanExecute()
    {
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        OffsetSelectedCommand.NotifyCanExecuteChanged();
    }

    public void Dispose()
    {
        _overlayCoordinator.Dispose();
        Machine.Dispose();
    }
}
