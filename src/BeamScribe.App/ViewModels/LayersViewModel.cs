using System.Collections.ObjectModel;
using System.ComponentModel;
using BeamScribe.App.Services;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeamScribe.App.ViewModels;

public sealed partial class LayersViewModel : ObservableObject, IDisposable
{
    private readonly Func<LaserDocument> _getDocument;
    private readonly SelectionState _selection;
    private readonly UndoRedoManager _undoRedo;
    private readonly JsonStore _store;
    private readonly IDialogService _dialogs;
    private readonly Action _onLayersOrCanvasChanged;
    private readonly Action? _onDocumentDirty;
    private readonly List<LaserLayer> _trackedLayers = new();
    private int _suppressionDepth;
    private Guid? _activeCoalescedEditLayerId;
    private string? _activeCoalescedEditPropertyName;

    public ObservableCollection<LaserLayer> Layers { get; } = new();

    [ObservableProperty] public partial LaserLayer? SelectedLayer { get; set; }

    public Array OperationModes => Enum.GetValues<LaserOperationMode>();
    public Array AirAssistModes => Enum.GetValues<AirAssistMode>();
    public string[] LayerPalette { get; } =
    {
        "#DC2626", "#2563EB", "#059669", "#C25E00", "#7C3AED", "#DB2777", "#0891B2", "#111827"
    };

    public event Action<LaserLayer?>? ActiveLayerChanged;

    public LayersViewModel(
        Func<LaserDocument> getDocument,
        SelectionState selection,
        UndoRedoManager undoRedo,
        JsonStore store,
        IDialogService dialogs,
        Action onLayersOrCanvasChanged,
        Action? onDocumentDirty = null)
    {
        _getDocument = getDocument;
        _selection = selection;
        _undoRedo = undoRedo;
        _store = store;
        _dialogs = dialogs;
        _onLayersOrCanvasChanged = onLayersOrCanvasChanged;
        _onDocumentDirty = onDocumentDirty;
    }

    private bool IsTrackingSuppressed => _suppressionDepth > 0;

    partial void OnSelectedLayerChanged(LaserLayer? value)
    {
        ResetActiveEditTracking();
        ActiveLayerChanged?.Invoke(value);
    }

    public void SyncFromDocument()
    {
        _suppressionDepth++;
        try
        {
            ResetActiveEditTracking();
            DetachTrackedLayers();

            var doc = _getDocument();
            var prevId = SelectedLayer?.Id;
            Layers.Clear();
            foreach (var l in doc.Layers.OrderBy(l => l.Order))
            {
                AttachLayer(l);
                Layers.Add(l);
            }
            SelectedLayer = Layers.FirstOrDefault(l => l.Id == prevId) ?? Layers.FirstOrDefault();
        }
        finally
        {
            _suppressionDepth--;
        }
    }

    private void AttachLayer(LaserLayer layer)
    {
        layer.PropertyChanging += OnLayerPropertyChanging;
        layer.PropertyChanged += OnLayerPropertyChanged;
        _trackedLayers.Add(layer);
    }

    private void DetachTrackedLayers()
    {
        foreach (var layer in _trackedLayers)
        {
            layer.PropertyChanging -= OnLayerPropertyChanging;
            layer.PropertyChanged -= OnLayerPropertyChanged;
        }
        _trackedLayers.Clear();
    }

    private void ResetActiveEditTracking()
    {
        _activeCoalescedEditLayerId = null;
        _activeCoalescedEditPropertyName = null;
    }

    private void OnLayerPropertyChanging(object? sender, PropertyChangingEventArgs e)
    {
        if (IsTrackingSuppressed || sender is not LaserLayer layer)
        {
            return;
        }

        string? propertyName = e.PropertyName;
        if (propertyName is nameof(LaserLayer.IsVisible) or nameof(LaserLayer.IsOutputEnabled))
        {
            ResetActiveEditTracking();
            return;
        }

        if (!IsUndoTrackedEditableProperty(propertyName))
        {
            return;
        }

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
        if (IsTrackingSuppressed || sender is not LaserLayer)
        {
            return;
        }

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

    [RelayCommand]
    private void AddLayer()
    {
        var layer = DocumentEditor.AddLayer(_getDocument(), _undoRedo);
        SyncFromDocument();
        SelectedLayer = layer;
        _onLayersOrCanvasChanged();
    }

    [RelayCommand]
    private void DeleteLayer()
    {
        var fallback = DocumentEditor.DeleteLayer(_getDocument(), SelectedLayer, _undoRedo);
        if (fallback == null) return;
        SyncFromDocument();
        SelectedLayer = fallback;
        _onLayersOrCanvasChanged();
    }

    [RelayCommand]
    private void MoveLayerUp()
    {
        if (!DocumentEditor.MoveLayer(_getDocument(), SelectedLayer, -1, _undoRedo)) return;
        SyncFromDocument();
        _onLayersOrCanvasChanged();
    }

    [RelayCommand]
    private void MoveLayerDown()
    {
        if (!DocumentEditor.MoveLayer(_getDocument(), SelectedLayer, +1, _undoRedo)) return;
        SyncFromDocument();
        _onLayersOrCanvasChanged();
    }

    [RelayCommand]
    private void AssignSelectedToLayer()
    {
        if (SelectedLayer == null) return;
        AssignSelectedToLayer(SelectedLayer.Id);
    }

    public void AssignSelectedToLayer(Guid layerId)
    {
        if (DocumentEditor.AssignLayer(_getDocument(), _selection.SelectedIds, layerId, _undoRedo))
        {
            _onLayersOrCanvasChanged();
        }
    }

    public void AddLayerAndAssignSelected()
    {
        var doc = _getDocument();
        var layer = DocumentEditor.AddLayerAndAssignShapes(doc, _selection.SelectedIds, _undoRedo);
        SyncFromDocument();
        SelectedLayer = layer;
        _onLayersOrCanvasChanged();
    }

    [RelayCommand]
    private void OpenPresetsLibrary()
    {
        var doc = _getDocument();
        var target = SelectedLayer;
        bool batchSuppressed = false;
        try
        {
            _dialogs.ShowPresetsDialog(
                _store,
                target,
                onApplied: () =>
                {
                    if (batchSuppressed)
                    {
                        _suppressionDepth--;
                        batchSuppressed = false;
                    }

                    SyncFromDocument();
                    _onLayersOrCanvasChanged();
                },
                onBeforeApply: () =>
                {
                    if (!batchSuppressed)
                    {
                        _suppressionDepth++;
                        batchSuppressed = true;
                    }

                    ResetActiveEditTracking();
                    if (target != null)
                    {
                        _undoRedo.PushCheckpoint($"Apply Preset to {target.Name}", doc);
                    }
                });
        }
        finally
        {
            if (batchSuppressed)
            {
                _suppressionDepth--;
            }
        }
    }

    public void Dispose()
    {
        ResetActiveEditTracking();
        DetachTrackedLayers();
    }
}
