using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using SkiaSharp;

namespace BeamScribe.App.Controls;

internal sealed class CanvasShapePathCache : IDisposable
{
    public const int EvictionThresholdFrames = 120;

    private sealed class CachedLeafPath
    {
        public IReadOnlyList<Polyline2D> Polylines;
        public SKPath Path;
        public long LastSeenFrame;

        public CachedLeafPath(IReadOnlyList<Polyline2D> polylines, SKPath path, long lastSeenFrame)
        {
            Polylines = polylines;
            Path = path;
            LastSeenFrame = lastSeenFrame;
        }
    }

    private readonly SKPathBuilder _pathBuilder = new();
    private readonly Dictionary<ShapeItem, CachedLeafPath> _leafPathCache = new(ReferenceEqualityComparer.Instance);
    private readonly List<ShapeItem> _evictScratch = new();
    private LaserDocument? _cachedDocument;
    private long _frameNumber;
    private bool _disposed;

    public int CachedCount => _leafPathCache.Count;
    public int LastRebuiltPathCount { get; private set; }

    public void BeginFrame(LaserDocument doc)
    {
        LastRebuiltPathCount = 0;
        if (!ReferenceEquals(_cachedDocument, doc))
        {
            Clear();
            _cachedDocument = doc;
        }
        _frameNumber++;
    }

    public SKPath GetOrBuildWorldPath(ShapeItem leaf, IReadOnlyList<Polyline2D> polys)
    {
        if (_leafPathCache.TryGetValue(leaf, out var cached))
        {
            cached.LastSeenFrame = _frameNumber;
            if (ReferenceEquals(cached.Polylines, polys))
            {
                return cached.Path;
            }

            var rebuiltPath = BuildWorldPath(polys);
            cached.Path.Dispose();
            cached.Path = rebuiltPath;
            cached.Polylines = polys;
            LastRebuiltPathCount++;
            return rebuiltPath;
        }

        var path = BuildWorldPath(polys);
        _leafPathCache[leaf] = new CachedLeafPath(polys, path, _frameNumber);
        LastRebuiltPathCount++;
        return path;
    }

    public void EvictStaleIfNeeded(int drawnLeafCount)
    {
        if (_leafPathCache.Count <= drawnLeafCount)
        {
            return;
        }

        _evictScratch.Clear();
        foreach (var (leaf, entry) in _leafPathCache)
        {
            if (_frameNumber - entry.LastSeenFrame >= EvictionThresholdFrames)
            {
                _evictScratch.Add(leaf);
            }
        }

        for (int i = 0; i < _evictScratch.Count; i++)
        {
            var leaf = _evictScratch[i];
            if (_leafPathCache.Remove(leaf, out var entry))
            {
                entry.Path.Dispose();
            }
        }
        _evictScratch.Clear();
    }

    public void Clear()
    {
        foreach (var entry in _leafPathCache.Values)
        {
            entry.Path.Dispose();
        }
        _leafPathCache.Clear();
    }

    private SKPath BuildWorldPath(IReadOnlyList<Polyline2D> polys)
    {
        _pathBuilder.Reset();
        for (int p = 0; p < polys.Count; p++)
        {
            var poly = polys[p];
            var pts = poly.Points;
            if (pts.Count < 2) continue;
            var first = pts[0];
            _pathBuilder.MoveTo((float)first.X, (float)first.Y);
            for (int i = 1; i < pts.Count; i++)
            {
                var pt = pts[i];
                _pathBuilder.LineTo((float)pt.X, (float)pt.Y);
            }
            if (poly.IsClosed) _pathBuilder.Close();
        }

        var skPath = _pathBuilder.Detach();
        skPath.FillType = SKPathFillType.EvenOdd;
        return skPath;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        Clear();
        _cachedDocument = null;
        _pathBuilder.Dispose();
    }
}
