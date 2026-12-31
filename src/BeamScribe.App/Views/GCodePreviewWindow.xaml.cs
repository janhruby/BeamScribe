using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using BeamScribe.App.ViewModels;
using SkiaSharp;
using SkiaSharp.Views.Desktop;

namespace BeamScribe.App.Views;

public partial class GCodePreviewWindow : Window
{
    internal static readonly SKColor DefaultCutColor = ToolpathPreviewRenderer.DefaultCutColor;

    private readonly GCodePreviewViewModel _vm;
    private readonly DispatcherTimer _playTimer;
    private readonly Dictionary<Guid, SKColor> _layerColors;
    private readonly ToolpathPreviewRenderer _renderer = new();
    private bool _disposed;

    public GCodePreviewWindow(GCodePreviewViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        _layerColors = ParseLayerColors(vm.LayerColors);

        _vm.PropertyChanged += OnVmPropertyChanged;
        _playTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
        _playTimer.Tick += OnPlayTick;
        Closed += OnWindowClosed;
    }

    internal static Dictionary<Guid, SKColor> ParseLayerColors(IReadOnlyDictionary<Guid, string> layerColors) =>
        ToolpathPreviewRenderer.ParseLayerColors(layerColors);

    internal static SKColor ParseLayerColor(string? hex) =>
        ToolpathPreviewRenderer.ParseLayerColor(hex);

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _playTimer.Stop();
        _playTimer.Tick -= OnPlayTick;
        _vm.PropertyChanged -= OnVmPropertyChanged;

        if (_disposed) return;
        _disposed = true;
        _renderer.Dispose();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GCodePreviewViewModel.ScrubMoveIndex))
        {
            PreviewCanvas.InvalidateVisual();
        }
        else if (e.PropertyName == nameof(GCodePreviewViewModel.IsPlaying))
        {
            if (_vm.IsPlaying)
            {
                _playTimer.Start();
            }
            else
            {
                _playTimer.Stop();
            }
        }
    }

    private void OnPlayTick(object? sender, EventArgs e) => _vm.AdvancePlaybackTick();

    private void OnPaintPreview(object? sender, SKPaintSurfaceEventArgs e)
    {
        if (_disposed) return;

        _renderer.Render(
            e.Surface.Canvas,
            e.Info.Width,
            (float)PreviewCanvas.ActualWidth,
            (float)PreviewCanvas.ActualHeight,
            _vm.Machine.WorkAreaWidthMm,
            _vm.Machine.WorkAreaHeightMm,
            _vm.Job.Moves,
            _vm.ScrubMoveIndex,
            _layerColors);
    }
}
