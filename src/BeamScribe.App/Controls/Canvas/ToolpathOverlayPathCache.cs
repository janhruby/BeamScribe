using BeamScribe.Core.Toolpath;
using SkiaSharp;

namespace BeamScribe.App.Controls;

internal sealed class ToolpathOverlayPathCache : IDisposable
{
    private readonly SkiaSegmentPathBucket _travelBucket = new();
    private readonly SkiaSegmentPathBucket _overscanBucket = new();
    private readonly SkiaSegmentPathBucket _cutBucket = new();
    private ToolpathJob? _cachedJob;
    private int _cachedMoveCount;
    private bool _disposed;

    public SKPath? TravelPath => _travelBucket.GetPath();
    public SKPath? OverscanPath => _overscanBucket.GetPath();
    public SKPath? CutPath => _cutBucket.GetPath();
    public int CachedMoveCount => _cachedMoveCount;
    public int RebuildCount { get; private set; }
    public bool HasCachedPaths => _travelBucket.HasSegments || _overscanBucket.HasSegments || _cutBucket.HasSegments;

    public void Update(ToolpathJob job)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(job);

        int moveCount = job.Moves.Count;
        if (ReferenceEquals(_cachedJob, job) && _cachedMoveCount == moveCount)
        {
            return;
        }

        Reset();
        _cachedJob = job;
        _cachedMoveCount = moveCount;

        if (moveCount == 0)
        {
            return;
        }

        RebuildCount++;
        var moves = job.Moves;
        for (int i = 0; i < moveCount; i++)
        {
            var move = moves[i];
            var a = new SKPoint((float)move.Start.X, (float)move.Start.Y);
            var b = new SKPoint((float)move.End.X, (float)move.End.Y);
            if (move.IsTravel)
            {
                _travelBucket.AddSegment(a, b);
            }
            else if (move.IsOverscan)
            {
                _overscanBucket.AddSegment(a, b);
            }
            else
            {
                _cutBucket.AddSegment(a, b);
            }
        }
    }

    public void Reset()
    {
        if (_disposed) return;
        if (_cachedJob is null && _cachedMoveCount == 0 && !HasCachedPaths) return;

        _travelBucket.Reset();
        _overscanBucket.Reset();
        _cutBucket.Reset();
        _cachedJob = null;
        _cachedMoveCount = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _travelBucket.Dispose();
        _overscanBucket.Dispose();
        _cutBucket.Dispose();
        _cachedJob = null;
        _cachedMoveCount = 0;
    }
}
