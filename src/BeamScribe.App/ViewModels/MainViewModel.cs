using System.Globalization;
using System.IO;
using BeamScribe.App.Controls;
using BeamScribe.App.Services;
using BeamScribe.App.Workflows;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeamScribe.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly IWorkspaceSession _session;
    private readonly IJsonStore _store;
    private readonly IProjectFileWorkflow _fileWorkflow;
    private readonly IShapeEditWorkflow _editWorkflow;
    private readonly IToolpathWorkflow _toolpathWorkflow;
    private readonly IAppUpdateCoordinator _updateCoordinator;
    private readonly IFeatureDialogService _featureDialogs;

    public UndoRedoManager UndoRedo => _session.UndoRedo;
    public SelectionState Selection => _session.Selection;
    public LaserDocument Document => _session.Document;
    public AppSettings Settings => _session.Settings;
    public MachineProfile ActiveMachine => _session.ActiveMachine;
    public string? CurrentProjectPath => _session.CurrentProjectPath;
    public Array OriginModes => Enum.GetValues<OriginMode>();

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

    [ObservableProperty] public partial bool IsFileOperationBusy { get; set; }
    [ObservableProperty] public partial bool IsEditOperationBusy { get; set; }

    internal Task? LastOverlayBuildTask => _toolpathWorkflow.LastOverlayBuildTask;

    public MainViewModel(
        IWorkspaceSession session,
        IJsonStore store,
        IProjectFileWorkflow fileWorkflow,
        IShapeEditWorkflow editWorkflow,
        IToolpathWorkflow toolpathWorkflow,
        IAppUpdateCoordinator updateCoordinator,
        LayersViewModel layers,
        TransformBarViewModel transformBar,
        MachineControlViewModel machine,
        IFeatureDialogService featureDialogs)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(fileWorkflow);
        ArgumentNullException.ThrowIfNull(editWorkflow);
        ArgumentNullException.ThrowIfNull(toolpathWorkflow);
        ArgumentNullException.ThrowIfNull(updateCoordinator);
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(transformBar);
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(featureDialogs);

        _session = session;
        _store = store;
        _fileWorkflow = fileWorkflow;
        _editWorkflow = editWorkflow;
        _toolpathWorkflow = toolpathWorkflow;
        _updateCoordinator = updateCoordinator;
        _featureDialogs = featureDialogs;
        Layers = layers;
        TransformBar = transformBar;
        Machine = machine;

        _session.SuppressDirtyTracking = true;
        OriginMode = _session.Document.OriginMode;
        JobAnchor = _session.Document.JobAnchor;
        _session.SuppressDirtyTracking = false;

        SnapToGrid = Settings.SnapToGrid;
        ShowGrid = Settings.ShowGrid;
        ShowToolpathOverlay = Settings.ShowToolpathOverlay;
        AutoMapImportLayers = Settings.AutoMapImportLayers;
        CheckForUpdatesOnStartup = Settings.CheckForUpdatesOnStartup;
        GridSpacingMm = Settings.GridSpacingMm;
        UpdateBannerMessage = string.Empty;
        UpdateBannerActionText = string.Empty;
        ActiveTool = CanvasTool.Select;
        CursorCoordsText = "X: 0.00  Y: 0.00 mm";
        ZoomText = "100%";
        IsDirty = false;
        WindowTitle = "BeamScribe - Untitled";

        WireEvents();
        Layers.SyncFromDocument();
        foreach (var warn in _store.LoadWarnings) Machine.AppendConsole($"[WARN] {warn}");
    }

    private void WireEvents()
    {
        _session.DocumentChanged += OnSessionDocumentChanged;
        _session.DocumentMutated += OnSessionDocumentMutated;
        _session.StateChanged += SyncFromSessionState;
        _fileWorkflow.StateChanged += () => IsFileOperationBusy = _fileWorkflow.IsBusy;
        _fileWorkflow.LogMessage += Machine.AppendConsole;
        _editWorkflow.StateChanged += () => IsEditOperationBusy = _editWorkflow.IsBusy;
        _toolpathWorkflow.StateChanged += () => IsGeneratingToolpath = _toolpathWorkflow.IsGenerating;
        _toolpathWorkflow.LogMessage += Machine.AppendConsole;
        _updateCoordinator.StateChanged += SyncFromUpdateCoordinator;
        _updateCoordinator.LogMessage += Machine.AppendConsole;
        Layers.ActiveLayerChanged += layer =>
        {
            if (_session.Canvas != null && layer != null) _session.Canvas.ActiveLayerId = layer.Id;
        };
        Machine.LaserHeadMoved += (pos, firing) =>
        {
            if (_session.Canvas is not { } canvas) return;
            Point2D? nextPos = (pos.HasValue || !Machine.IsConnected) ? pos : canvas.LaserHeadPosMm;
            if (canvas.LaserHeadPosMm == nextPos && canvas.LaserIsFiring == firing) return;
            canvas.SetLaserHeadState(nextPos, firing);
        };
        Selection.Changed += () =>
        {
            TransformBar.SyncFromSelection();
            OffsetSelectedCommand.NotifyCanExecuteChanged();
            _session.Canvas?.InvalidateCanvas();
        };
        UndoRedo.HistoryChanged += () =>
        {
            _session.MarkDirty();
            RefreshCanExecute();
        };
    }

    public void AttachCanvas(ICanvasController canvas)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        _session.Canvas = canvas;
        canvas.SnapToGrid = SnapToGrid;
        canvas.ShowGrid = ShowGrid;
        canvas.GridSpacingMm = GridSpacingMm;
        canvas.ShowToolpathOverlay = ShowToolpathOverlay;
        canvas.AboutToMutateDocument += desc => UndoRedo.PushCheckpoint(desc, Document);
        canvas.InteractiveTransformChanged += preview => TransformBar.SyncFromInteractivePreview(preview);
        canvas.DocumentMutated += () =>
        {
            _session.MarkDirty();
            TransformBar.SyncFromSelection();
            _toolpathWorkflow.ScheduleOverlayRebuild(ShowToolpathOverlay);
        };
        canvas.CursorMovedMm += pt => CursorCoordsText = string.Format(CultureInfo.InvariantCulture, "X: {0:0.00}  Y: {1:0.00} mm", pt.X, pt.Y);
        canvas.ZoomChanged += pct => ZoomText = string.Format(CultureInfo.InvariantCulture, "{0:0}%", pct);
        canvas.TextToolRequested += pt => { if (CanExecuteEditOperation() && _editWorkflow.AddTextAt(pt, Layers.SelectedLayer?.Id)) ActiveTool = CanvasTool.Select; };
        canvas.ToolCompleted += _ => ActiveTool = CanvasTool.Select;
        canvas.Bind(Document, ActiveMachine, Layers.SelectedLayer?.Id ?? Document.EnsureDefaultLayer().Id, Selection);
    }

    private void OnSessionDocumentChanged()
    {
        _session.SuppressDirtyTracking = true;
        try
        {
            OriginMode = Document.OriginMode;
            JobAnchor = Document.JobAnchor;
            Layers.SyncFromDocument();
            RefreshCanvas();
        }
        finally { _session.SuppressDirtyTracking = false; }
        SyncFromSessionState();
    }

    private void OnSessionDocumentMutated(bool scheduleOverlayRebuild)
    {
        Layers.SyncFromDocument();
        _session.Canvas?.Bind(Document, ActiveMachine, Layers.SelectedLayer?.Id ?? Document.EnsureDefaultLayer().Id, Selection);
        if (scheduleOverlayRebuild) _toolpathWorkflow.ScheduleOverlayRebuild(ShowToolpathOverlay);
        TransformBar.SyncFromSelection();
        OffsetSelectedCommand.NotifyCanExecuteChanged();
    }

    private void SyncFromSessionState()
    {
        IsDirty = _session.IsDirty;
        UpdateWindowTitle();
        RefreshCanExecute();
    }

    private void SyncFromUpdateCoordinator()
    {
        IsCheckingForUpdates = _updateCoordinator.IsCheckingForUpdates;
        IsDownloadingUpdate = _updateCoordinator.IsDownloadingUpdate;
        IsUpdateBannerVisible = _updateCoordinator.IsBannerVisible;
        UpdateBannerMessage = _updateCoordinator.BannerMessage;
        UpdateBannerActionText = _updateCoordinator.BannerActionText;
    }

    partial void OnActiveToolChanged(CanvasTool value) { if (_session.Canvas != null) _session.Canvas.ActiveTool = value; }
    partial void OnSnapToGridChanged(bool value) { Settings.SnapToGrid = value; _store.SaveSettings(Settings); if (_session.Canvas != null) _session.Canvas.SnapToGrid = value; }
    partial void OnShowGridChanged(bool value) { Settings.ShowGrid = value; _store.SaveSettings(Settings); if (_session.Canvas != null) { _session.Canvas.ShowGrid = value; _session.Canvas.InvalidateCanvas(); } }
    partial void OnGridSpacingMmChanged(double value) { if (value <= 0) return; Settings.GridSpacingMm = value; _store.SaveSettings(Settings); if (_session.Canvas != null) { _session.Canvas.GridSpacingMm = value; _session.Canvas.InvalidateCanvas(); } }
    partial void OnShowToolpathOverlayChanged(bool value) { Settings.ShowToolpathOverlay = value; _store.SaveSettings(Settings); _toolpathWorkflow.ScheduleOverlayRebuild(value, reportLimitError: value); }
    partial void OnAutoMapImportLayersChanged(bool value) { Settings.AutoMapImportLayers = value; _store.SaveSettings(Settings); }
    partial void OnCheckForUpdatesOnStartupChanged(bool value) { Settings.CheckForUpdatesOnStartup = value; _store.SaveSettings(Settings); }
    partial void OnOriginModeChanged(OriginMode value) { if (Document.OriginMode == value) return; Document.OriginMode = value; _session.MarkDirty(); }
    partial void OnJobAnchorChanged(AnchorPoint value) { if (Document.JobAnchor == value) return; Document.JobAnchor = value; _session.MarkDirty(); }
    partial void OnIsDirtyChanged(bool value) => UpdateWindowTitle();
    partial void OnIsFileOperationBusyChanged(bool value) => NotifyDocumentCommandsCanExecuteChanged();
    partial void OnIsEditOperationBusyChanged(bool value) => NotifyDocumentCommandsCanExecuteChanged();

    public void MarkDocumentDirty() => _session.MarkDirty();

    private void UpdateWindowTitle()
    {
        string baseTitle = string.IsNullOrEmpty(CurrentProjectPath) ? "BeamScribe - Untitled" : $"BeamScribe - {Path.GetFileName(CurrentProjectPath)}";
        WindowTitle = IsDirty ? $"{baseTitle} *" : baseTitle;
    }

    public void RefreshCanvas()
    {
        _session.Canvas?.Bind(Document, ActiveMachine, Layers.SelectedLayer?.Id ?? Document.EnsureDefaultLayer().Id, Selection);
        _toolpathWorkflow.ScheduleOverlayRebuild(ShowToolpathOverlay);
        TransformBar.SyncFromSelection();
        OffsetSelectedCommand.NotifyCanExecuteChanged();
    }

    private bool CanExecuteFileOperation() => !IsFileOperationBusy && !IsEditOperationBusy;
    private bool CanExecuteEditOperation() => !IsEditOperationBusy && !IsFileOperationBusy;
    private bool CanGenerateToolpath() => !IsGeneratingToolpath;
    private bool CanUndo() => CanExecuteEditOperation() && UndoRedo.CanUndo;
    private bool CanRedo() => CanExecuteEditOperation() && UndoRedo.CanRedo;
    private bool CanOffsetSelected() => CanExecuteEditOperation() && _editWorkflow.CanOffsetSelected();
    private bool CanCheckForUpdates() => !IsCheckingForUpdates && !IsDownloadingUpdate;
    private bool CanApplyBannerUpdate() => !IsDownloadingUpdate;

    public Task<bool> ConfirmCloseAsync()
    {
        if (!IsDirty) return Task.FromResult(true);
        if (!CanExecuteFileOperation()) return Task.FromResult(false);
        return _fileWorkflow.ConfirmCloseAsync();
    }

    public Task InitializeOnStartupAsync() => Task.WhenAll(Machine.TryAutoConnectOnStartupAsync(), CheckForUpdatesInBackgroundAsync());
    public Task CheckForUpdatesInBackgroundAsync() => _updateCoordinator.CheckForUpdatesInBackgroundAsync(CheckForUpdatesOnStartup);

    [RelayCommand(CanExecute = nameof(CanExecuteFileOperation))] private Task NewProjectAsync() => CanExecuteFileOperation() ? _fileWorkflow.NewProjectAsync() : Task.CompletedTask;
    [RelayCommand(CanExecute = nameof(CanExecuteFileOperation))] private Task OpenProjectAsync() => CanExecuteFileOperation() ? _fileWorkflow.OpenProjectAsync() : Task.CompletedTask;
    [RelayCommand(CanExecute = nameof(CanExecuteFileOperation))] private Task SaveProjectAsync() => CanExecuteFileOperation() ? _fileWorkflow.SaveProjectAsync() : Task.CompletedTask;
    [RelayCommand(CanExecute = nameof(CanExecuteFileOperation))] private Task SaveProjectAsAsync() => CanExecuteFileOperation() ? _fileWorkflow.SaveProjectAsAsync() : Task.CompletedTask;
    [RelayCommand(CanExecute = nameof(CanExecuteFileOperation))] private Task ImportFileAsync() => CanExecuteFileOperation() ? _fileWorkflow.ImportFileAsync(Layers.SelectedLayer?.Id) : Task.CompletedTask;
    [RelayCommand(CanExecute = nameof(CanGenerateToolpath))] private Task ExportGCodeAsync() => _toolpathWorkflow.ExportGCodeAsync();
    [RelayCommand(CanExecute = nameof(CanGenerateToolpath))] private Task PreviewToolpathAsync() => _toolpathWorkflow.PreviewToolpathAsync();
    [RelayCommand(CanExecute = nameof(CanUndo))] private void Undo() { if (CanUndo()) _editWorkflow.Undo(); }
    [RelayCommand(CanExecute = nameof(CanRedo))] private void Redo() { if (CanRedo()) _editWorkflow.Redo(); }
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void DeleteSelected() { if (CanExecuteEditOperation()) _editWorkflow.DeleteSelected(); }
    [RelayCommand] private void CopySelected() => _editWorkflow.CopySelected();
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void Paste() { if (CanExecuteEditOperation()) _editWorkflow.Paste(); }
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void DuplicateSelected() { if (CanExecuteEditOperation()) _editWorkflow.DuplicateSelected(); }
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void GroupSelected() { if (CanExecuteEditOperation()) _editWorkflow.GroupSelected(); }
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void UngroupSelected() { if (CanExecuteEditOperation()) _editWorkflow.UngroupSelected(); }
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private Task GridArrayAsync() => CanExecuteEditOperation() ? _editWorkflow.GridArrayAsync() : Task.CompletedTask;
    [RelayCommand(CanExecute = nameof(CanOffsetSelected))] private Task OffsetSelectedAsync() => CanOffsetSelected() ? _editWorkflow.OffsetSelectedAsync() : Task.CompletedTask;
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void AlignLeft() { if (CanExecuteEditOperation()) _editWorkflow.Align(AlignMode.Left); }
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void AlignRight() { if (CanExecuteEditOperation()) _editWorkflow.Align(AlignMode.Right); }
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void AlignCenterX() { if (CanExecuteEditOperation()) _editWorkflow.Align(AlignMode.CenterX); }
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void AlignTop() { if (CanExecuteEditOperation()) _editWorkflow.Align(AlignMode.Top); }
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void AlignBottom() { if (CanExecuteEditOperation()) _editWorkflow.Align(AlignMode.Bottom); }
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void AlignCenterY() { if (CanExecuteEditOperation()) _editWorkflow.Align(AlignMode.CenterY); }
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void CenterOnBed() { if (CanExecuteEditOperation()) _editWorkflow.CenterOnBed(); }
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void FlipHorizontal() { if (CanExecuteEditOperation()) _editWorkflow.Flip(horizontal: true); }
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void FlipVertical() { if (CanExecuteEditOperation()) _editWorkflow.Flip(horizontal: false); }
    [RelayCommand(CanExecute = nameof(CanExecuteEditOperation))] private void Nudge(string direction) { if (CanExecuteEditOperation()) _editWorkflow.Nudge(direction, SnapToGrid, GridSpacingMm); }
    [RelayCommand] private void ZoomToFit() => _session.RequestZoomToFit();
    [RelayCommand(CanExecute = nameof(CanCheckForUpdates))] private Task CheckForUpdatesAsync() => _updateCoordinator.CheckForUpdatesAsync(() => Machine.IsJobRunning || Machine.IsLaserFiring);
    [RelayCommand(CanExecute = nameof(CanApplyBannerUpdate))] private Task ApplyBannerUpdateAsync() => _updateCoordinator.ApplyBannerUpdateAsync(() => Machine.IsJobRunning || Machine.IsLaserFiring);
    [RelayCommand] private void DismissUpdateBanner() => _updateCoordinator.DismissBanner();

    [RelayCommand]
    private void OpenMachineSettings()
    {
        if (_featureDialogs.ShowMachineSettingsDialog(ActiveMachine.Id) is not { } profile) return;
        _session.SetActiveMachine(profile);
        Machine.ApplyMachineProfile(profile);
        Settings.SelectedMachineProfileId = profile.Id;
        _store.SaveSettings(Settings);
        RefreshCanvas();
        _session.RequestZoomToFit();
    }

    [RelayCommand]
    private void ShowAbout()
    {
        var info = new AboutDialogInfo(_updateCoordinator.CurrentVersion, _updateCoordinator.RepositoryUrl, _updateCoordinator.IsInstalled);
        _featureDialogs.ShowAboutDialog(info, () => { if (CheckForUpdatesCommand.CanExecute(null)) CheckForUpdatesCommand.Execute(null); });
    }

    private void NotifyDocumentCommandsCanExecuteChanged()
    {
        NewProjectCommand.NotifyCanExecuteChanged(); OpenProjectCommand.NotifyCanExecuteChanged();
        SaveProjectCommand.NotifyCanExecuteChanged(); SaveProjectAsCommand.NotifyCanExecuteChanged();
        ImportFileCommand.NotifyCanExecuteChanged(); UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged(); DeleteSelectedCommand.NotifyCanExecuteChanged();
        PasteCommand.NotifyCanExecuteChanged(); DuplicateSelectedCommand.NotifyCanExecuteChanged();
        GroupSelectedCommand.NotifyCanExecuteChanged(); UngroupSelectedCommand.NotifyCanExecuteChanged();
        GridArrayCommand.NotifyCanExecuteChanged(); OffsetSelectedCommand.NotifyCanExecuteChanged();
        AlignLeftCommand.NotifyCanExecuteChanged(); AlignRightCommand.NotifyCanExecuteChanged();
        AlignCenterXCommand.NotifyCanExecuteChanged(); AlignTopCommand.NotifyCanExecuteChanged();
        AlignBottomCommand.NotifyCanExecuteChanged(); AlignCenterYCommand.NotifyCanExecuteChanged();
        CenterOnBedCommand.NotifyCanExecuteChanged(); FlipHorizontalCommand.NotifyCanExecuteChanged();
        FlipVerticalCommand.NotifyCanExecuteChanged(); NudgeCommand.NotifyCanExecuteChanged();
    }

    private void RefreshCanExecute()
    {
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        OffsetSelectedCommand.NotifyCanExecuteChanged();
    }

    public void Dispose()
    {
        Layers.Dispose();
        _toolpathWorkflow.Dispose();
        Machine.Dispose();
    }
}
