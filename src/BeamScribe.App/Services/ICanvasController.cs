using BeamScribe.App.Controls;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;

namespace BeamScribe.App.Services;

public interface ICanvasController
{
    Guid ActiveLayerId { get; set; }
    CanvasTool ActiveTool { get; set; }
    bool ShowGrid { get; set; }
    bool SnapToGrid { get; set; }
    double GridSpacingMm { get; set; }
    bool ShowToolpathOverlay { get; set; }
    ToolpathJob? ToolpathOverlay { get; set; }
    Point2D? LaserHeadPosMm { get; set; }
    bool LaserIsFiring { get; set; }
    bool IsInteractiveDragActive { get; }

    event Action<string>? AboutToMutateDocument;
    event Action<InteractiveTransformPreview>? InteractiveTransformChanged;
    event Action? DocumentMutated;
    event Action<Point2D>? CursorMovedMm;
    event Action<double>? ZoomChanged;
    event Action<Point2D>? TextToolRequested;
    event Action<CanvasTool>? ToolCompleted;

    void Bind(LaserDocument doc, MachineProfile machine, Guid activeLayerId, SelectionState? selection = null);
    void InvalidateCanvas();
    void ZoomToFit();
    void SetToolpathOverlay(ToolpathJob? job, long version = 0);
    void SetLaserHeadState(Point2D? positionMm, bool isFiring);
    void RefreshContextMenu();
}
