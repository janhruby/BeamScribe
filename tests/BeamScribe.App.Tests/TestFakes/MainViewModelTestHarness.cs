using BeamScribe.App.Services;
using BeamScribe.App.ViewModels;
using BeamScribe.App.Workflows;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Grbl;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;
using BeamScribe.Core.Webhooks;

namespace BeamScribe.App.Tests.TestFakes;

internal static class MainViewModelTestHarness
{
    public static MainViewModel CreateMainViewModel(
        IDialogService dialogs,
        IJsonStore store,
        IAppUpdateService updateService,
        Func<LaserDocument, MachineProfile, CancellationToken, ToolpathJob>? generateToolpath = null,
        Func<string, Task<string>>? readAllTextAsync = null,
        Func<string, string, Task>? writeAllTextAsync = null,
        Func<string, IEnumerable<string>, Task>? writeAllLinesAsync = null,
        Func<LaserDocument, string>? serializeProject = null,
        Func<string, LaserDocument>? deserializeProject = null,
        Func<string, LaserDocument, ImportOptions, ImportResult>? importDxf = null,
        Func<string, LaserDocument, ImportOptions, ImportResult>? importSvg = null,
        Action<Uri>? openExternalUri = null,
        Func<IReadOnlyList<ShapeItem>, IReadOnlySet<Guid>, Guid, double, OffsetCornerStyle, double, List<ShapeItem>>? computeOffsetShapes = null,
        Func<IReadOnlyList<ShapeItem>, Rect2D, int, int, double, double, List<ShapeItem>>? computeGridArray = null,
        IUiDispatcher? dispatcher = null)
    {
        var settings = store.LoadSettings();
        var profiles = store.LoadMachineProfiles();
        var activeMachine = profiles.FirstOrDefault(p => p.Id == settings.SelectedMachineProfileId) ?? profiles.First();
        var doc = LaserDocument.CreateDefault();
        doc.OriginMode = activeMachine.DefaultOriginMode;
        var session = new WorkspaceSession(doc, activeMachine, settings);
        var uiDispatcher = dispatcher ?? new WpfUiDispatcher();

        var fileSystem = new FakeFileSystem
        {
            ReadAllTextAsyncHandler = readAllTextAsync,
            WriteAllTextAsyncHandler = writeAllTextAsync,
            WriteAllLinesAsyncHandler = writeAllLinesAsync
        };
        var serializer = new FakeProjectSerializer
        {
            SerializeHandler = serializeProject,
            DeserializeHandler = deserializeProject
        };
        var importer = new FakeVectorImporter
        {
            ImportDxfHandler = importDxf,
            ImportSvgHandler = importSvg
        };
        var toolpathGenerator = new FakeToolpathGenerator { GenerateHandler = generateToolpath };
        var editor = new FakeDocumentEditor
        {
            ComputeOffsetShapesHandler = computeOffsetShapes,
            ComputeGridArrayHandler = computeGridArray
        };
        var launcher = new FakeExternalProcessLauncher { OnOpenUri = openExternalUri };

        var fileWorkflow = new ProjectFileWorkflow(session, fileSystem, serializer, importer, dialogs, dialogs);
        var editWorkflow = new ShapeEditWorkflow(session, editor, dialogs, dialogs);
        var emitter = new GCodeEmitterService();
        var toolpathWorkflow = new ToolpathWorkflow(session, toolpathGenerator, emitter, fileSystem, dialogs, dialogs, dialogs, uiDispatcher);
        var updateCoordinator = new AppUpdateCoordinator(updateService, dialogs, launcher, uiDispatcher);
        var webhooks = new JobWebhookCoordinator(new HttpJobWebhookClient());
        var grbl = new GrblController();
        var jobExecution = new JobExecutionService(session, grbl, toolpathGenerator, emitter, webhooks, dialogs);

        var transformBar = new TransformBarViewModel(
            () => session.Document,
            session.Selection,
            session.UndoRedo,
            editor,
            () => session.NotifyDocumentMutated(scheduleOverlayRebuild: true));
        var layers = new LayersViewModel(
            () => session.Document,
            session.Selection,
            session.UndoRedo,
            editor,
            dialogs,
            () => session.NotifyDocumentMutated(scheduleOverlayRebuild: true),
            session.MarkDirty);
        var machine = new MachineControlViewModel(session, grbl, store, jobExecution, uiDispatcher, dialogs);

        return new MainViewModel(
            session,
            store,
            fileWorkflow,
            editWorkflow,
            toolpathWorkflow,
            updateCoordinator,
            layers,
            transformBar,
            machine,
            dialogs);
    }

    public static MachineControlViewModel CreateMachineControlViewModel(
        Func<LaserDocument> getDocument,
        Func<MachineProfile> getMachine,
        AppSettings settings,
        IJsonStore store,
        IDialogService dialogs,
        Func<LaserDocument, MachineProfile, CancellationToken, ToolpathJob>? generateToolpath = null,
        IGrblController? grbl = null,
        IJobWebhookClient? webhookClient = null,
        IUiDispatcher? dispatcher = null)
    {
        var session = new DelegatingWorkspaceSession(getDocument, getMachine, settings);
        var controller = grbl ?? new GrblController();
        var generator = new FakeToolpathGenerator { GenerateHandler = generateToolpath };
        var emitter = new GCodeEmitterService();
        var webhooks = new JobWebhookCoordinator(webhookClient ?? new HttpJobWebhookClient());
        var jobExecution = new JobExecutionService(session, controller, generator, emitter, webhooks, dialogs);
        return new MachineControlViewModel(session, controller, store, jobExecution, dispatcher ?? new WpfUiDispatcher(), dialogs);
    }

    private sealed class DelegatingWorkspaceSession : IWorkspaceSession
    {
        private readonly Func<LaserDocument> _getDocument;
        private readonly Func<MachineProfile> _getMachine;

        public LaserDocument Document => _getDocument();
        public MachineProfile ActiveMachine => _getMachine();
        public AppSettings Settings { get; }
        public UndoRedoManager UndoRedo { get; } = new();
        public SelectionState Selection { get; } = new();
        public string? CurrentProjectPath { get; set; }
        public bool IsDirty { get; set; }
        public bool SuppressDirtyTracking { get; set; }
        public ICanvasController? Canvas { get; set; }

        public event Action? DocumentChanged;
        public event Action<bool>? DocumentMutated;
        public event Action<MachineProfile>? ActiveMachineChanged;
        public event Action? CanvasInvalidationRequested;
        public event Action? ZoomToFitRequested;
        public event Action? StateChanged;

        public DelegatingWorkspaceSession(Func<LaserDocument> getDocument, Func<MachineProfile> getMachine, AppSettings settings)
        {
            _getDocument = getDocument;
            _getMachine = getMachine;
            Settings = settings;
        }

        public void ReplaceDocument(LaserDocument document, string? projectPath, bool markDirty = false) => DocumentChanged?.Invoke();
        public void SetActiveMachine(MachineProfile machine) => ActiveMachineChanged?.Invoke(machine);
        public void NotifyDocumentMutated(bool scheduleOverlayRebuild = true) => DocumentMutated?.Invoke(scheduleOverlayRebuild);
        public void MarkDirty() { IsDirty = true; StateChanged?.Invoke(); }
        public void ClearDirty() { IsDirty = false; StateChanged?.Invoke(); }
        public void RequestCanvasInvalidation() => CanvasInvalidationRequested?.Invoke();
        public void RequestZoomToFit() => ZoomToFitRequested?.Invoke();
        public void NotifyStateChanged() => StateChanged?.Invoke();
    }
}
