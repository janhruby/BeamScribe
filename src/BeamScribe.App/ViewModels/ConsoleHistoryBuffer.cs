namespace BeamScribe.App.ViewModels;

internal sealed class ConsoleHistoryBuffer
{
    private readonly List<string> _entries = new();
    private int _index = -1;

    public void Add(string command)
    {
        _entries.Add(command);
        _index = _entries.Count;
    }

    public string? MoveUp()
    {
        if (_entries.Count == 0) return null;
        _index = Math.Max(0, _index - 1);
        return _entries[_index];
    }

    public string? MoveDown()
    {
        if (_entries.Count == 0) return null;
        _index = Math.Min(_entries.Count, _index + 1);
        return _index < _entries.Count ? _entries[_index] : string.Empty;
    }
}
