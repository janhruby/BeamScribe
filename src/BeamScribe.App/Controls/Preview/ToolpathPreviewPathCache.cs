using BeamScribe.App.Controls;
using BeamScribe.App.Theme;
using BeamScribe.Core.Toolpath;
using SkiaSharp;

namespace BeamScribe.App.Views;

internal sealed class ToolpathPreviewPathCache : IDisposable
{
    private const double Margin = 24.0;

    private readonly SkiaSegmentPathBucket _travelBucket = new();
    private readonly SkiaSegmentPathBucket _overscanBucket = new();
    private readonly Dictionary<SKColor, SkiaSegmentPathBucket> _cutBucketsByColor = new();
    private readonly Dictionary<SKColor, SKPath?> _cutPathsView = new();
    private float _cachedWidth;
    private float _cachedHeight;
    private double _cachedBedWidth;
    private double _cachedBedHeight;
    private int _cachedMoveCount;
    private bool _disposed;

    public SKPath? TravelPath => _travelBucket.GetPath();
    public SKPath? OverscanPath => _overscanBucket.GetPath();
    public IReadOnlyDictionary<SKColor, SKPath?> CutPathsByColor
    {
        get
        {
            foreach (var (color, bucket) in _cutBucketsByColor)
            {
                _cutPathsView[color] = bucket.GetPath();
            }
            return _cutPathsView;
        }
    }
    public SKPoint? HeadPoint { get; private set; }
    public int CachedMoveCount => _cachedMoveCount;
    public int RebuildCount { get; private set; }

    public void Update(
        IReadOnlyList<ToolpathMove> moves,
        int scrubMoveIndex,
        float canvasWidth,
        float canvasHeight,
        double bedWidth,
        double bedHeight,
        IReadOnlyDictionary<Guid, SKColor> layerColors)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (canvasWidth < 20f || canvasHeight < 20f)
        {
            return;
        }

        int limit = Math.Clamp(scrubMoveIndex, 0, moves.Count);

        bool geometryChanged =
            Math.Abs(canvasWidth - _cachedWidth) > 0.01f ||
            Math.Abs(canvasHeight - _cachedHeight) > 0.01f ||
            Math.Abs(bedWidth - _cachedBedWidth) > 0.001 ||
            Math.Abs(bedHeight - _cachedBedHeight) > 0.001;

        bool scrubbedBackward = limit < _cachedMoveCount;

        if (geometryChanged || scrubbedBackward)
        {
            ResetPaths();
            _cachedWidth = canvasWidth;
            _cachedHeight = canvasHeight;
            _cachedBedWidth = bedWidth;
            _cachedBedHeight = bedHeight;
            if (limit > 0)
            {
                RebuildCount++;
            }
        }

        if (limit == 0 || limit == _cachedMoveCount)
        {
            return;
        }

        double zoom = Math.Min((canvasWidth - 2 * Margin) / bedWidth, (canvasHeight - 2 * Margin) / bedHeight);
        double ox = (canvasWidth - bedWidth * zoom) * 0.5;
        double oy = (canvasHeight - bedHeight * zoom) * 0.5 + bedHeight * zoom;

        for (int i = _cachedMoveCount; i < limit; i++)
        {
            var m = moves[i];
            var a = new SKPoint((float)(ox + m.Start.X * zoom), (float)(oy - m.Start.Y * zoom));
            var b = new SKPoint((float)(ox + m.End.X * zoom), (float)(oy - m.End.Y * zoom));
            HeadPoint = b;

            if (m.IsTravel)
            {
                _travelBucket.AddSegment(a, b);
            }
            else if (m.IsOverscan)
            {
                _overscanBucket.AddSegment(a, b);
            }
            else
            {
                var col = layerColors.TryGetValue(m.LayerId, out var parsed)
                    ? parsed
                    : ToolpathPalette.DefaultCutColor;
                if (!_cutBucketsByColor.TryGetValue(col, out var cutBucket))
                {
                    cutBucket = new SkiaSegmentPathBucket();
                    _cutBucketsByColor[col] = cutBucket;
                }
                cutBucket.AddSegment(a, b);
            }
        }

        _cachedMoveCount = limit;
    }

    public void ResetPaths()
    {
        _travelBucket.Reset();
        _overscanBucket.Reset();
        foreach (var bucket in _cutBucketsByColor.Values)
        {
            bucket.Reset();
        }
        _cutPathsView.Clear();
        _cachedMoveCount = 0;
        HeadPoint = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _travelBucket.Dispose();
        _overscanBucket.Dispose();
        foreach (var bucket in _cutBucketsByColor.Values)
        {
            bucket.Dispose();
        }
        _cutBucketsByColor.Clear();
        _cutPathsView.Clear();
        _cachedMoveCount = 0;
        HeadPoint = null;
    }
}
