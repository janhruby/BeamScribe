using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly JsonStore _store;
    private readonly IDialogService _dialogs;
    private readonly IAppUpdateService _updateService;
    private readonly SvgImporter _svgImporter = new();
    private readonly DxfImporter _dxfImporter = new();
    private readonly Func<LaserDocument, MachineProfile, CancellationToken, ToolpathJob> _generateToolpath;
    private readonly ToolpathOverlayCoordinator _overlayCoordinator;

    private LaserCanvasControl? _canvas;
    private List<ShapeItem> _clipboard = new();
    private string? _availableUpdateVersion;
    private string? _availableReleaseUrl;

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
        Func<LaserDocument, MachineProfile, CancellationToken, ToolpathJob>? generateToolpath)
    {
        _store = store ?? new JsonStore();
        _dialogs = dialogs ?? new WpfDialogService();
        _updateService = updateService ?? new VelopackUpdateService();
        var defaultGenerator = new ToolpathGenerator();
        _generateToolpath = generateToolpath ?? defaultGenerator.Generate;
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
        OriginMode = Document.OriginMode;
        JobAnchor = Document.JobAnchor;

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
        WindowTitle = "BeamScribe - Untitled";

        TransformBar = new TransformBarViewModel(() => Document, Selection, UndoRedo, RefreshCanvas);
        Layers = new LayersViewModel(() => Document, Selection, UndoRedo, _store, _dialogs, RefreshCanvas);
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
            _canvas?.InvalidateCanvas();
        };
        UndoRedo.HistoryChanged += RefreshCanExecute;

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
        _canvas.InteractiveTransformChanged += () => TransformBar.SyncFromSelection();
        _canvas.DocumentMutated += () =>
        {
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

    partial void OnOriginModeChanged(OriginMode value) => Document.OriginMode = value;
    partial void OnJobAnchorChanged(AnchorPoint value) => Document.JobAnchor = value;

    public void RefreshCanvas()
    {
        _canvas?.Bind(Document, ActiveMachine, Layers.SelectedLayer?.Id ?? Document.EnsureDefaultLayer().Id, Selection);
        RebuildToolpathOverlayIfShown();
        TransformBar.SyncFromSelection();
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

    [RelayCommand]
    private void NewProject()
    {
        Document = LaserDocument.CreateDefault();
        Document.OriginMode = ActiveMachine.DefaultOriginMode;
        OriginMode = Document.OriginMode;
        JobAnchor = Document.JobAnchor;
        CurrentProjectPath = null;
        WindowTitle = "BeamScribe - Untitled";
        UndoRedo.Clear();
        Selection.Clear();
        Layers.SyncFromDocument();
        RefreshCanvas();
        _canvas?.ZoomToFit();
    }

    [RelayCommand]
    private void OpenProject()
    {
        string? path = _dialogs.OpenFile("BeamScribe Project (*.bsproj)|*.bsproj");
        if (path == null) return;

        try
        {
            const long maxProjectBytes = 50L * 1024 * 1024;
            var fileInfo = new FileInfo(path);
            if (fileInfo.Length > maxProjectBytes)
            {
                throw new InvalidDataException($"Project file exceeds maximum supported size of {maxProjectBytes / (1024 * 1024)} MB.");
            }

            Document = LaserDocument.DeserializeFromJson(File.ReadAllText(path));
            OriginMode = Document.OriginMode;
            JobAnchor = Document.JobAnchor;
            CurrentProjectPath = path;
            WindowTitle = $"BeamScribe - {Path.GetFileName(path)}";
            UndoRedo.Clear();
            Selection.Clear();
            Layers.SyncFromDocument();
            RefreshCanvas();
            _canvas?.ZoomToFit();
        }
        catch (Exception ex)
        {
            _dialogs.ShowError($"Failed to open project:\n{ex.Message}", "Open Project Error");
        }
    }

    [RelayCommand]
    private void SaveProject()
    {
        if (string.IsNullOrEmpty(CurrentProjectPath))
        {
            SaveProjectAs();
            return;
        }
        File.WriteAllText(CurrentProjectPath, Document.SerializeToJson());
        WindowTitle = $"BeamScribe - {Path.GetFileName(CurrentProjectPath)}";
    }

    [RelayCommand]
    private void SaveProjectAs()
    {
        string? path = _dialogs.SaveFile("BeamScribe Project (*.bsproj)|*.bsproj", ".bsproj", "project.bsproj");
        if (path == null) return;
        CurrentProjectPath = path;
        SaveProject();
    }

    [RelayCommand]
    private void ImportFile()
    {
        string? path = _dialogs.OpenFile("Vector Files (*.svg;*.dxf)|*.svg;*.dxf|SVG Files (*.svg)|*.svg|DXF Files (*.dxf)|*.dxf");
        if (path == null) return;

        try
        {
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

            // Stage import so canceling out of validation leaves Document and UndoRedo untouched.
            var stagingDoc = new LaserDocument
            {
                Layers = new List<LaserLayer>(Document.Layers)
            };

            string fileName = Path.GetFileName(path);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            ImportResult res = ext switch
            {
                ".dxf" => _dxfImporter.ImportFile(path, stagingDoc, options),
                ".svg" => _svgImporter.ImportFile(path, stagingDoc, options),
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

    [RelayCommand(CanExecute = nameof(CanGenerateToolpath))]
    private async Task ExportGCodeAsync()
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
                    var gcode = job.Moves.Count > 0
                        ? GCodeEmitter.Emit(job, machineSnapshot, originMode, jobAnchor)
                        : new List<string>();
                    return (job, gcode);
                });
            }
            catch (ToolpathLimitExceededException ex)
            {
                Machine.AppendConsole($"[WARN] Export G-Code blocked: {ex.Message}");
                _dialogs.ShowError(ex.Message, "Toolpath Limit Exceeded");
                return;
            }

            if (result.Job.Moves.Count == 0)
            {
                _dialogs.ShowInfo("Nothing to export (no enabled shapes or layers).", "Export G-Code");
                return;
            }

            string? path = _dialogs.SaveFile("G-Code Files (*.gcode;*.nc)|*.gcode;*.nc", ".gcode", "laser_job.gcode");
            if (path != null)
            {
                File.WriteAllLines(path, result.GCode);
                Machine.AppendConsole($"Exported {result.GCode.Count} G-code lines to {path}");
            }
        }
        finally
        {
            IsGeneratingToolpath = false;
        }
    }

    // --- Edit & Arrange ---

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        if (!UndoRedo.Undo(Document)) return;
        Selection.Clear();
        Layers.SyncFromDocument();
        RefreshCanvas();
    }
    private bool CanUndo() => UndoRedo.CanUndo;

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo()
    {
        if (!UndoRedo.Redo(Document)) return;
        Selection.Clear();
        Layers.SyncFromDocument();
        RefreshCanvas();
    }
    private bool CanRedo() => UndoRedo.CanRedo;

    [RelayCommand]
    private void DeleteSelected()
    {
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

    [RelayCommand]
    private void Paste()
    {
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

    [RelayCommand]
    private void DuplicateSelected()
    {
        CopySelected();
        Paste();
    }

    [RelayCommand]
    private void GroupSelected()
    {
        var group = DocumentEditor.GroupShapes(Document, Selection.SelectedIds, UndoRedo);
        if (group == null) return;
        Selection.SelectSingle(group.Id);
        RefreshCanvas();
    }

    [RelayCommand]
    private void UngroupSelected()
    {
        var children = DocumentEditor.UngroupShapes(Document, Selection.SelectedIds, UndoRedo);
        if (children.Count == 0) return;
        Selection.SetSelection(children.Select(c => c.Id));
        RefreshCanvas();
    }

    [RelayCommand]
    private void GridArray()
    {
        if (Selection.SelectedIds.Count == 0) return;
        var dlg = _dialogs.ShowGridArrayDialog();
        if (dlg == null) return;

        var created = DocumentEditor.CreateGridArray(Document, Selection.SelectedIds, dlg.Rows, dlg.Columns, dlg.XGapMm, dlg.YGapMm, UndoRedo);
        if (created.Count > 0)
        {
            Selection.AddRange(created.Select(c => c.Id));
            RefreshCanvas();
        }
    }

    [RelayCommand] private void AlignLeft() => Align(AlignMode.Left);
    [RelayCommand] private void AlignRight() => Align(AlignMode.Right);
    [RelayCommand] private void AlignCenterX() => Align(AlignMode.CenterX);
    [RelayCommand] private void AlignTop() => Align(AlignMode.Top);
    [RelayCommand] private void AlignBottom() => Align(AlignMode.Bottom);
    [RelayCommand] private void AlignCenterY() => Align(AlignMode.CenterY);

    private void Align(AlignMode mode)
    {
        if (DocumentEditor.AlignShapes(Document, Selection.SelectedIds, mode, UndoRedo))
        {
            RefreshCanvas();
        }
    }

    [RelayCommand]
    private void CenterOnBed()
    {
        if (DocumentEditor.CenterOnBed(Document, Selection.SelectedIds, ActiveMachine, UndoRedo))
        {
            RefreshCanvas();
        }
    }

    [RelayCommand]
    private void FlipHorizontal()
    {
        if (DocumentEditor.FlipShapes(Document, Selection.SelectedIds, horizontal: true, UndoRedo))
        {
            RefreshCanvas();
        }
    }

    [RelayCommand]
    private void FlipVertical()
    {
        if (DocumentEditor.FlipShapes(Document, Selection.SelectedIds, horizontal: false, UndoRedo))
        {
            RefreshCanvas();
        }
    }

    [RelayCommand]
    private void Nudge(string direction)
    {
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
    private async Task PreviewToolpathAsync()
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
                    var gcode = GCodeEmitter.Emit(job, machineSnapshot, originMode, jobAnchor);
                    return (job, gcode);
                });
            }
            catch (ToolpathLimitExceededException ex)
            {
                Machine.AppendConsole($"[WARN] Toolpath preview blocked: {ex.Message}");
                _dialogs.ShowError(ex.Message, "Toolpath Limit Exceeded");
                return;
            }

            _dialogs.ShowGCodePreview(result.Job, machineSnapshot, docSnapshot.Layers, result.GCode);
        }
        finally
        {
            IsGeneratingToolpath = false;
        }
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

                    if (_updateService.IsInstalled)
                    {
                        if (Machine.IsJobRunning || Machine.IsLaserFiring)
                        {
                            _dialogs.ShowInfo(
                                $"BeamScribe v{result.TargetVersion} is available.\n\nPlease stop the active laser job before installing the update.",
                                "Update Available");
                            return;
                        }

                        bool confirmed = _dialogs.ConfirmInfo(
                            $"BeamScribe v{result.TargetVersion} is available (current: v{_updateService.CurrentVersion}).\n\nDownload and restart BeamScribe now to install?",
                            "Update Available");
                        if (!confirmed)
                        {
                            return;
                        }

                        await DownloadAndInstallUpdateAsync(result.TargetVersion);
                    }
                    else
                    {
                        bool openRelease = _dialogs.ConfirmInfo(
                            $"BeamScribe v{result.TargetVersion} is available (current: v{_updateService.CurrentVersion}).\n\nOpen the GitHub Releases page to download it?",
                            "Update Available");
                        if (openRelease)
                        {
                            OpenExternalUrl(result.ReleaseUrl ?? $"{_updateService.RepositoryUrl.TrimEnd('/')}/releases/latest");
                        }
                    }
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
        if (_updateService.IsInstalled)
        {
            if (Machine.IsJobRunning || Machine.IsLaserFiring)
            {
                _dialogs.ShowInfo(
                    $"BeamScribe v{_availableUpdateVersion} is available.\n\nPlease stop the active laser job before installing the update.",
                    "Update Available");
                return;
            }

            await DownloadAndInstallUpdateAsync(_availableUpdateVersion);
            return;
        }

        OpenExternalUrl(_availableReleaseUrl ?? $"{_updateService.RepositoryUrl.TrimEnd('/')}/releases/latest");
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
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Machine.AppendConsole($"[WARN] Could not open release page: {ex.Message}");
            _dialogs.ShowError($"Could not open link:\n{ex.Message}", "Open Link");
        }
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
    }

    public void Dispose()
    {
        _overlayCoordinator.Dispose();
        Machine.Dispose();
    }
}
