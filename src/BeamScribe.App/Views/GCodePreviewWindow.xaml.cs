using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using BeamScribe.App.ViewModels;
using SkiaSharp;
using SkiaSharp.Views.Desktop;

namespace BeamScribe.App.Views;

public partial class GCodePreviewWindow : Window
{
    private readonly GCodePreviewViewModel _vm;
    private readonly DispatcherTimer _playTimer;

    public GCodePreviewWindow(GCodePreviewViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        _vm.PropertyChanged += OnVmPropertyChanged;
        _playTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
        _playTimer.Tick += OnPlayTick;
        Closed += (_, _) => _playTimer.Stop();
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

        SKPoint ToPx(double x, double y) => new((float)(ox + x * zoom), (float)(oy - y * zoom));

        var bl = ToPx(0, 0);
        var tr = ToPx(bedW, bedH);
        using var bedFill = new SKPaint { Color = new SKColor(0xF4, 0xF5, 0xF7), Style = SKPaintStyle.Fill };
        using var bedStroke = new SKPaint { Color = new SKColor(0x6B, 0x72, 0x80), StrokeWidth = 1f, Style = SKPaintStyle.Stroke };
        var bedRect = new SKRect(bl.X, tr.Y, tr.X, bl.Y);
        canvas.DrawRect(bedRect, bedFill);
        canvas.DrawRect(bedRect, bedStroke);

        using var travelPaint = new SKPaint
        {
            Color = new SKColor(0xDC, 0x26, 0x26, 140),
            StrokeWidth = 1f,
            PathEffect = SKPathEffect.CreateDash(new[] { 4f, 4f }, 0),
            IsAntialias = true
        };
        using var overscanPaint = new SKPaint
        {
            Color = new SKColor(0x9C, 0xA3, 0xAF, 170),
            StrokeWidth = 1f,
            IsAntialias = true
        };
        using var cutPaint = new SKPaint
        {
            Color = new SKColor(0x25, 0x63, 0xEB),
            StrokeWidth = 1.5f,
            IsAntialias = true
        };

        int limit = Math.Clamp(_vm.ScrubMoveIndex, 0, _vm.Job.Moves.Count);
        SKPoint? headPt = null;

        for (int i = 0; i < limit; i++)
        {
            var m = _vm.Job.Moves[i];
            var a = ToPx(m.Start.X, m.Start.Y);
            var b = ToPx(m.End.X, m.End.Y);
            headPt = b;

            if (m.IsTravel)
            {
                canvas.DrawLine(a, b, travelPaint);
            }
            else if (m.IsOverscan)
            {
                canvas.DrawLine(a, b, overscanPaint);
            }
            else
            {
                if (_vm.LayerColors.TryGetValue(m.LayerId, out var hex) && SKColor.TryParse(hex, out var col))
                    cutPaint.Color = col;
                else
                    cutPaint.Color = new SKColor(0x25, 0x63, 0xEB);
                canvas.DrawLine(a, b, cutPaint);
            }
        }

        if (headPt.HasValue)
        {
            using var headPaint = new SKPaint { Color = new SKColor(0xEF, 0x44, 0x44), Style = SKPaintStyle.Fill, IsAntialias = true };
            canvas.DrawCircle(headPt.Value, 4.5f, headPaint);
        }

        canvas.Restore();
    }
}
