using BeamScribe.App.ViewModels;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Services;

public interface IWorkspaceSession
{
    LaserDocument Document { get; }
    MachineProfile ActiveMachine { get; }
    AppSettings Settings { get; }
    UndoRedoManager UndoRedo { get; }
    SelectionState Selection { get; }

    string? CurrentProjectPath { get; set; }
    bool IsDirty { get; set; }
    bool SuppressDirtyTracking { get; set; }
    ICanvasController? Canvas { get; set; }

    event Action? DocumentChanged;
    event Action<bool>? DocumentMutated;
    event Action<MachineProfile>? ActiveMachineChanged;
    event Action? CanvasInvalidationRequested;
    event Action? ZoomToFitRequested;
    event Action? StateChanged;

    void ReplaceDocument(LaserDocument document, string? projectPath, bool markDirty = false);
    void SetActiveMachine(MachineProfile machine);
    void NotifyDocumentMutated(bool scheduleOverlayRebuild = true);
    void MarkDirty();
    void ClearDirty();
    void RequestCanvasInvalidation();
    void RequestZoomToFit();
    void NotifyStateChanged();
}
