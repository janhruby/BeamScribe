using BeamScribe.Core.Toolpath;

namespace BeamScribe.App.Services;

public interface ICanvasController
{
    bool IsInteractiveDragActive { get; }

    void InvalidateCanvas();
    void ZoomToFit();
    void SetToolpathOverlay(ToolpathJob? job, long version);
    void SetLaserHeadPosition(double xMm, double yMm);
    void RefreshContextMenu();
}
