using BeamScribe.Core.Models;

namespace BeamScribe.Core.Editing;

public sealed class UndoRedoManager : IUndoRedoManager
{
    private const int MaxHistory = 100;
    private readonly BoundedRingBuffer<DocumentSnapshot> _undoHistory = new(MaxHistory);
    private readonly Stack<DocumentSnapshot> _redoStack = new();

    public bool CanUndo => _undoHistory.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;

    public event Action? HistoryChanged;

    private sealed record DocumentSnapshot(
        string Description,
        List<ShapeItem> Shapes,
        List<LaserLayer> Layers);

    private sealed class BoundedRingBuffer<T>(int capacity) where T : class
    {
        private readonly T?[] _items = new T?[capacity];
        private int _head;
        private int _count;

        public int Count => _count;

        public void Push(T item)
        {
            if (_count == _items.Length)
            {
                _items[_head] = item;
                _head = (_head + 1) % _items.Length;
            }
            else
            {
                int tail = (_head + _count) % _items.Length;
                _items[tail] = item;
                _count++;
            }
        }

        public T Pop()
        {
            if (_count == 0)
            {
                throw new InvalidOperationException("History buffer is empty.");
            }

            _count--;
            int tail = (_head + _count) % _items.Length;
            var item = _items[tail]!;
            _items[tail] = null;
            return item;
        }

        public void Clear()
        {
            Array.Clear(_items);
            _head = 0;
            _count = 0;
        }
    }

    public void PushCheckpoint(string description, LaserDocument doc)
    {
        var snap = Capture(description, doc);
        _undoHistory.Push(snap);
        _redoStack.Clear();
        HistoryChanged?.Invoke();
    }

    public bool Undo(LaserDocument doc)
    {
        if (_undoHistory.Count == 0) return false;
        var prev = _undoHistory.Pop();
        _redoStack.Push(new DocumentSnapshot(prev.Description, doc.Shapes, doc.Layers));
        doc.Shapes = prev.Shapes;
        doc.Layers = prev.Layers;
        HistoryChanged?.Invoke();
        return true;
    }

    public bool Redo(LaserDocument doc)
    {
        if (_redoStack.Count == 0) return false;
        var next = _redoStack.Pop();
        _undoHistory.Push(new DocumentSnapshot(next.Description, doc.Shapes, doc.Layers));
        doc.Shapes = next.Shapes;
        doc.Layers = next.Layers;
        HistoryChanged?.Invoke();
        return true;
    }

    public void Clear()
    {
        _undoHistory.Clear();
        _redoStack.Clear();
        HistoryChanged?.Invoke();
    }

    private static DocumentSnapshot Capture(string desc, LaserDocument doc) => new(
        desc,
        doc.Shapes.Select(s => s.CloneWithNewIds(preserveIds: true)).ToList(),
        doc.Layers.Select(l => l.Clone()).ToList());
}
