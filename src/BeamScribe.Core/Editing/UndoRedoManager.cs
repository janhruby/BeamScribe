using System;
using System.Collections.Generic;
using System.Linq;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Editing;

public sealed class UndoRedoManager
{
    private readonly Stack<DocumentSnapshot> _undoStack = new();
    private readonly Stack<DocumentSnapshot> _redoStack = new();
    private const int MaxHistory = 100;

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;

    public event Action? HistoryChanged;

    private sealed record DocumentSnapshot(
        string Description,
        List<ShapeItem> Shapes,
        List<LaserLayer> Layers);

    public void PushCheckpoint(string description, LaserDocument doc)
    {
        var snap = Capture(description, doc);
        _undoStack.Push(snap);
        if (_undoStack.Count > MaxHistory)
        {
            var items = _undoStack.ToArray();
            _undoStack.Clear();
            for (int i = Math.Min(items.Length - 1, MaxHistory - 1); i >= 0; i--)
            {
                _undoStack.Push(items[i]);
            }
        }
        _redoStack.Clear();
        HistoryChanged?.Invoke();
    }

    public bool Undo(LaserDocument doc)
    {
        if (_undoStack.Count == 0) return false;
        var prev = _undoStack.Pop();
        _redoStack.Push(Capture(prev.Description, doc));
        Restore(prev, doc);
        HistoryChanged?.Invoke();
        return true;
    }

    public bool Redo(LaserDocument doc)
    {
        if (_redoStack.Count == 0) return false;
        var next = _redoStack.Pop();
        _undoStack.Push(Capture(next.Description, doc));
        Restore(next, doc);
        HistoryChanged?.Invoke();
        return true;
    }

    public void Clear()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        HistoryChanged?.Invoke();
    }

    private static DocumentSnapshot Capture(string desc, LaserDocument doc) => new(
        desc,
        doc.Shapes.Select(s => s.CloneWithNewIds(preserveIds: true)).ToList(),
        doc.Layers.Select(l => l.Clone()).ToList());

    private static void Restore(DocumentSnapshot snap, LaserDocument doc)
    {
        doc.Shapes = snap.Shapes.Select(s => s.CloneWithNewIds(preserveIds: true)).ToList();
        doc.Layers = snap.Layers.Select(l => l.Clone()).ToList();
    }
}
