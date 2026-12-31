using System.ComponentModel;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Models;

namespace BeamScribe.App.ViewModels;

internal sealed class LayerEditUndoTracker : IDisposable
{
    private readonly Func<LaserDocument> _getDocument;
    private readonly UndoRedoManager _undoRedo;
    private readonly Action _onLayersOrCanvasChanged;
    private readonly Action? _onDocumentDirty;
    private readonly List<LaserLayer> _trackedLayers = new();

    private int _suppressionDepth;
    private Guid? _activeCoalescedEditLayerId;
    private string? _activeCoalescedEditPropertyName;

    public bool IsSuppressed => _suppressionDepth > 0;

    public LayerEditUndoTracker(
        Func<LaserDocument> getDocument,
        UndoRedoManager undoRedo,
        Action onLayersOrCanvasChanged,
        Action? onDocumentDirty)
    {
        _getDocument = getDocument;
        _undoRedo = undoRedo;
        _onLayersOrCanvasChanged = onLayersOrCanvasChanged;
        _onDocumentDirty = onDocumentDirty;
    }

    public void BeginSuppress() => _suppressionDepth++;

    public void EndSuppress() => _suppressionDepth--;

    public void Attach(LaserLayer layer)
    {
        layer.PropertyChanging += OnLayerPropertyChanging;
        layer.PropertyChanged += OnLayerPropertyChanged;
        _trackedLayers.Add(layer);
    }

    public void DetachAll()
    {
        foreach (var layer in _trackedLayers)
        {
            layer.PropertyChanging -= OnLayerPropertyChanging;
            layer.PropertyChanged -= OnLayerPropertyChanged;
        }
        _trackedLayers.Clear();
    }

    public void ResetActiveEditTracking()
    {
        _activeCoalescedEditLayerId = null;
        _activeCoalescedEditPropertyName = null;
    }

    private void OnLayerPropertyChanging(object? sender, PropertyChangingEventArgs e)
    {
        if (IsSuppressed || sender is not LaserLayer layer) return;

        string? propertyName = e.PropertyName;
        if (propertyName is nameof(LaserLayer.IsVisible) or nameof(LaserLayer.IsOutputEnabled))
        {
            ResetActiveEditTracking();
            return;
        }

        if (!IsUndoTrackedEditableProperty(propertyName)) return;

        if (propertyName == nameof(LaserLayer.Name))
        {
            if (_activeCoalescedEditLayerId == layer.Id &&
                _activeCoalescedEditPropertyName == nameof(LaserLayer.Name))
            {
                return;
            }

            _undoRedo.PushCheckpoint($"Edit Layer {layer.Name}", _getDocument());
            _activeCoalescedEditLayerId = layer.Id;
            _activeCoalescedEditPropertyName = nameof(LaserLayer.Name);
            return;
        }

        ResetActiveEditTracking();
        _undoRedo.PushCheckpoint($"Edit Layer {layer.Name}", _getDocument());
    }

    private void OnLayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (IsSuppressed || sender is not LaserLayer) return;

        string? propertyName = e.PropertyName;
        if (AffectsCanvasOrToolpath(propertyName))
        {
            _onLayersOrCanvasChanged();
        }
        else if (propertyName == nameof(LaserLayer.Name))
        {
            _onDocumentDirty?.Invoke();
        }
    }

    private static bool IsUndoTrackedEditableProperty(string? propertyName) => propertyName is
        nameof(LaserLayer.Name) or
        nameof(LaserLayer.ColorHex) or
        nameof(LaserLayer.Mode) or
        nameof(LaserLayer.SpeedMmPerMin) or
        nameof(LaserLayer.PowerPercent) or
        nameof(LaserLayer.Passes) or
        nameof(LaserLayer.HatchIntervalMm) or
        nameof(LaserLayer.HatchAngleDeg) or
        nameof(LaserLayer.OverscanMm) or
        nameof(LaserLayer.KerfOffsetMm) or
        nameof(LaserLayer.DashLengthMm) or
        nameof(LaserLayer.DashGapMm) or
        nameof(LaserLayer.AirAssistMode);

    private static bool AffectsCanvasOrToolpath(string? propertyName) => propertyName is
        nameof(LaserLayer.ColorHex) or
        nameof(LaserLayer.Mode) or
        nameof(LaserLayer.IsVisible) or
        nameof(LaserLayer.IsOutputEnabled) or
        nameof(LaserLayer.SpeedMmPerMin) or
        nameof(LaserLayer.PowerPercent) or
        nameof(LaserLayer.Passes) or
        nameof(LaserLayer.HatchIntervalMm) or
        nameof(LaserLayer.HatchAngleDeg) or
        nameof(LaserLayer.OverscanMm) or
        nameof(LaserLayer.KerfOffsetMm) or
        nameof(LaserLayer.DashLengthMm) or
        nameof(LaserLayer.DashGapMm) or
        nameof(LaserLayer.AirAssistMode);

    public void Dispose()
    {
        ResetActiveEditTracking();
        DetachAll();
    }
}
