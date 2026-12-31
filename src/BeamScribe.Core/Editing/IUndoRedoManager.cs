using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Editing;

public interface IUndoRedoManager
{
    bool CanUndo { get; }
    bool CanRedo { get; }
    event Action? HistoryChanged;

    void PushCheckpoint(string description, LaserDocument doc);
    bool Undo(LaserDocument doc);
    bool Redo(LaserDocument doc);
    void Clear();
}
