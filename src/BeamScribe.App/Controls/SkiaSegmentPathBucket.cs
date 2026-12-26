using SkiaSharp;

namespace BeamScribe.App.Controls;

internal sealed class SkiaSegmentPathBucket : IDisposable
{
    private readonly SKPathBuilder _builder = new();
    private SKPath? _snapshot;
    private bool _hasSegments;
    private bool _dirty;

    public bool HasSegments => _hasSegments;

    public SKPath? GetPath()
    {
        if (!_hasSegments) return null;
        if (_dirty || _snapshot is null)
        {
            _snapshot?.Dispose();
            _snapshot = _builder.Snapshot();
            _dirty = false;
        }
        return _snapshot;
    }

    public void AddSegment(SKPoint a, SKPoint b)
    {
        _builder.MoveTo(a);
        _builder.LineTo(b);
        _hasSegments = true;
        _dirty = true;
    }

    public void Reset()
    {
        if (!_hasSegments && _snapshot is null) return;
        _builder.Reset();
        _snapshot?.Dispose();
        _snapshot = null;
        _hasSegments = false;
        _dirty = false;
    }

    public void Dispose()
    {
        _snapshot?.Dispose();
        _snapshot = null;
        _builder.Dispose();
        _hasSegments = false;
        _dirty = false;
    }
}
