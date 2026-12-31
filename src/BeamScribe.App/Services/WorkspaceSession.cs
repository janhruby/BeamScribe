using BeamScribe.App.ViewModels;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Services;

public sealed class WorkspaceSession : IWorkspaceSession
{
    public LaserDocument Document { get; private set; }
    public MachineProfile ActiveMachine { get; private set; }
    public AppSettings Settings { get; }
    public UndoRedoManager UndoRedo { get; }
    public SelectionState Selection { get; }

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

    public WorkspaceSession(
        LaserDocument document,
        MachineProfile activeMachine,
        AppSettings settings,
        UndoRedoManager? undoRedo = null,
        SelectionState? selection = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(activeMachine);
        ArgumentNullException.ThrowIfNull(settings);

        Document = document;
        ActiveMachine = activeMachine;
        Settings = settings;
        UndoRedo = undoRedo ?? new UndoRedoManager();
        Selection = selection ?? new SelectionState();
    }

    public void ReplaceDocument(LaserDocument document, string? projectPath, bool markDirty = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        Document = document;
        CurrentProjectPath = projectPath;
        IsDirty = markDirty;
        Selection.Clear();
        DocumentChanged?.Invoke();
        StateChanged?.Invoke();
    }

    public void SetActiveMachine(MachineProfile machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ActiveMachine = machine;
        ActiveMachineChanged?.Invoke(machine);
        StateChanged?.Invoke();
    }

    public void NotifyDocumentMutated(bool scheduleOverlayRebuild = true)
    {
        if (!SuppressDirtyTracking)
        {
            IsDirty = true;
        }
        DocumentMutated?.Invoke(scheduleOverlayRebuild);
        StateChanged?.Invoke();
    }

    public void MarkDirty()
    {
        if (SuppressDirtyTracking || IsDirty) return;
        IsDirty = true;
        StateChanged?.Invoke();
    }

    public void ClearDirty()
    {
        if (!IsDirty) return;
        IsDirty = false;
        StateChanged?.Invoke();
    }

    public void RequestCanvasInvalidation()
    {
        Canvas?.InvalidateCanvas();
        CanvasInvalidationRequested?.Invoke();
    }

    public void RequestZoomToFit()
    {
        Canvas?.ZoomToFit();
        ZoomToFitRequested?.Invoke();
    }

    public void NotifyStateChanged() => StateChanged?.Invoke();
}
