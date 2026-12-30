using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;

namespace BeamScribe.App.Workflows;

public interface IShapeEditWorkflow
{
    bool IsBusy { get; }

    event Action? StateChanged;

    bool CanOffsetSelected();
    void Undo();
    void Redo();
    void DeleteSelected();
    void CopySelected();
    void Paste();
    void DuplicateSelected();
    void GroupSelected();
    void UngroupSelected();
    Task GridArrayAsync();
    Task OffsetSelectedAsync();
    void Align(AlignMode mode);
    void CenterOnBed();
    void Flip(bool horizontal);
    void Nudge(string direction, bool snapToGrid, double gridSpacingMm);
    bool AddTextAt(Point2D worldPt, Guid? selectedLayerId);
}
