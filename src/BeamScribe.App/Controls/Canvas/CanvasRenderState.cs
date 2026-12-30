using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;

namespace BeamScribe.App.Controls;

public sealed record CanvasRenderState(
    LaserDocument Document,
    MachineProfile Machine,
    IReadOnlySet<Guid> SelectedIds,
    Rect2D SelectionBounds,
    bool ShowToolpathOverlay,
    ToolpathJob? ToolpathOverlay,
    Point2D? LaserHeadPosMm,
    bool LaserIsFiring,
    bool IsMarquee,
    bool IsDrawPreview,
    CanvasTool ActiveTool,
    Point2D DragStartWorld,
    Point2D DragCurrentWorld,
    bool ShiftPressed,
    Matrix2D? DragDeltaMatrix = null);
