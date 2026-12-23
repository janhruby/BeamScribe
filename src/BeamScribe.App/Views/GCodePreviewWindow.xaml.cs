using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Toolpath;
using SkiaSharp;
using SkiaSharp.Views.Desktop;

namespace BeamScribe.App.Views;

public partial class GCodePreviewWindow : Window
{
    internal static readonly SKColor DefaultCutColor = new(0x25, 0x63, 0xEB);

    private readonly GCodePreviewViewModel _vm;
    private readonly DispatcherTimer _playTimer;
    private readonly Dictionary<Guid, SKColor> _layerColors;
    private readonly ToolpathPreviewPathCache _pathCache = new();

    private readonly SKPaint _bedFill = new() { Color = new SKColor(0xF4, 0xF5, 0xF7), Style = SKPaintStyle.Fill };
    private readonly SKPaint _bedStroke = new() { Color = new SKColor(0x6B, 0x72, 0x80), StrokeWidth = 1f, Style = SKPaintStyle.Stroke };
    private readonly SKPathEffect _travelDashEffect = SKPathEffect.CreateDash(new[] { 4f, 4f }, 0);
    private readonly SKPaint _travelPaint;
    private readonly SKPaint _overscanPaint = new()
    {
        Color = new SKColor(0x9C, 0xA3, 0xAF, 170),
        StrokeWidth = 1f,
        Style = SKPaintStyle.Stroke,
        IsAntialias = true
    };
    private readonly SKPaint _cutPaint = new()
    {
        Color = DefaultCutColor,
        StrokeWidth = 1.5f,
        Style = SKPaintStyle.Stroke,
        IsAntialias = true
    };
    private readonly SKPaint _headPaint = new()
    {
        Color = new SKColor(0xEF, 0x44, 0x44),
        Style = SKPaintStyle.Fill,
        IsAntialias = true
    };

    private bool _disposed;

    public GCodePreviewWindow(GCodePreviewViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        _layerColors = ParseLayerColors(vm.LayerColors);
        _travelPaint = new SKPaint
        {
            Color = new SKColor(0xDC, 0x26, 0x26, 140),
            StrokeWidth = 1f,
            Style = SKPaintStyle.Stroke,
            PathEffect = _travelDashEffect,
            IsAntialias = true
        };

        _vm.PropertyChanged += OnVmPropertyChanged;
        _playTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
        _playTimer.Tick += OnPlayTick;
        Closed += OnWindowClosed;
    }

    internal static Dictionary<Guid, SKColor> ParseLayerColors(IReadOnlyDictionary<Guid, string> layerColors)
    {
        var parsed = new Dictionary<Guid, SKColor>(layerColors.Count);
        foreach (var (layerId, hex) in layerColors)
        {
            parsed[layerId] = ParseLayerColor(hex);
        }
        return parsed;
    }

    internal static SKColor ParseLayerColor(string? hex)
    {
        return !string.IsNullOrWhiteSpace(hex) && SKColor.TryParse(hex, out var col)
            ? col
            : DefaultCutColor;
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _playTimer.Stop();
        _playTimer.Tick -= OnPlayTick;
        _vm.PropertyChanged -= OnVmPropertyChanged;

        if (_disposed) return;
        _disposed = true;

        _pathCache.Dispose();
        _bedFill.Dispose();
        _bedStroke.Dispose();
        _travelPaint.Dispose();
        _travelDashEffect.Dispose();
        _overscanPaint.Dispose();
        _cutPaint.Dispose();
        _headPaint.Dispose();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GCodePreviewViewModel.ScrubMoveIndex))
        {
            PreviewCanvas.InvalidateVisual();
        }
    }

    private void OnPlayToggleClick(object sender, RoutedEventArgs e)
    {
        if (_playTimer.IsEnabled)
        {
            _playTimer.Stop();
            PlayBtn.Content = "Play";
        }
        else
        {
            if (_vm.ScrubMoveIndex >= _vm.MaxMoveIndex)
            {
                _vm.ScrubMoveIndex = 0;
            }
            _playTimer.Start();
            PlayBtn.Content = "Pause";
        }
    }

    private void OnPlayTick(object? sender, EventArgs e)
    {
        int step = Math.Max(1, _vm.MaxMoveIndex / 160);
        if (_vm.ScrubMoveIndex + step >= _vm.MaxMoveIndex)
        {
            _vm.ScrubMoveIndex = _vm.MaxMoveIndex;
            _playTimer.Stop();
            PlayBtn.Content = "Play";
        }
        else
        {
            _vm.ScrubMoveIndex += step;
        }
    }

    private void OnPaintPreview(object? sender, SKPaintSurfaceEventArgs e)
    {
        if (_disposed) return;

        var canvas = e.Surface.Canvas;
        canvas.Clear(new SKColor(0x18, 0x19, 0x1C));

        double dpiX = PreviewCanvas.ActualWidth > 0 ? e.Info.Width / PreviewCanvas.ActualWidth : 1.0;
        canvas.Save();
        canvas.Scale((float)dpiX, (float)dpiX);

        float w = (float)PreviewCanvas.ActualWidth;
        float h = (float)PreviewCanvas.ActualHeight;
        if (w < 20 || h < 20)
        {
            canvas.Restore();
            return;
        }

        double bedW = Math.Max(10, _vm.Machine.WorkAreaWidthMm);
        double bedH = Math.Max(10, _vm.Machine.WorkAreaHeightMm);
        double margin = 24.0;
        double zoom = Math.Min((w - 2 * margin) / bedW, (h - 2 * margin) / bedH);
        double ox = (w - bedW * zoom) * 0.5;
        double oy = (h - bedH * zoom) * 0.5 + bedH * zoom;

        var bl = new SKPoint((float)ox, (float)oy);
        var tr = new SKPoint((float)(ox + bedW * zoom), (float)(oy - bedH * zoom));
        var bedRect = new SKRect(bl.X, tr.Y, tr.X, bl.Y);
        canvas.DrawRect(bedRect, _bedFill);
        canvas.DrawRect(bedRect, _bedStroke);

        _pathCache.Update(
            _vm.Job.Moves,
            _vm.ScrubMoveIndex,
            w,
            h,
            bedW,
            bedH,
            _layerColors);

        if (_pathCache.TravelPath is { IsEmpty: false } travelPath)
        {
            canvas.DrawPath(travelPath, _travelPaint);
        }

        if (_pathCache.OverscanPath is { IsEmpty: false } overscanPath)
        {
            canvas.DrawPath(overscanPath, _overscanPaint);
        }

        foreach (var (color, path) in _pathCache.CutPathsByColor)
        {
            if (path is null || path.IsEmpty) continue;
            _cutPaint.Color = color;
            canvas.DrawPath(path, _cutPaint);
        }

        if (_pathCache.HeadPoint.HasValue)
        {
            canvas.DrawCircle(_pathCache.HeadPoint.Value, 4.5f, _headPaint);
        }

        canvas.Restore();
    }
}

internal sealed class ToolpathPreviewPathCache : IDisposable
{
    private const double Margin = 24.0;

    private sealed class PathBucket : IDisposable
    {
        private readonly SKPathBuilder _builder = new();
        private SKPath? _snapshot;
        private bool _hasSegments;
        private bool _dirty;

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
        }
    }

    private readonly PathBucket _travelBucket = new();
    private readonly PathBucket _overscanBucket = new();
    private readonly Dictionary<SKColor, PathBucket> _cutBucketsByColor = new();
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
                    : GCodePreviewWindow.DefaultCutColor;
                if (!_cutBucketsByColor.TryGetValue(col, out var cutBucket))
                {
                    cutBucket = new PathBucket();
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
