using System.Collections.ObjectModel;
using BeamScribe.App.Services;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeamScribe.App.ViewModels;

public sealed partial class LayersViewModel : ObservableObject, IDisposable
{
    private readonly Func<LaserDocument> _getDocument;
    private readonly SelectionState _selection;
    private readonly UndoRedoManager _undoRedo;
    private readonly IDocumentEditor _editor;
    private readonly IFeatureDialogService _featureDialogs;
    private readonly Action _onLayersOrCanvasChanged;
    private readonly LayerEditUndoTracker _undoTracker;

    public ObservableCollection<LaserLayer> Layers { get; } = new();

    [ObservableProperty] public partial LaserLayer? SelectedLayer { get; set; }

    public Array OperationModes => Enum.GetValues<LaserOperationMode>();
    public Array AirAssistModes => Enum.GetValues<AirAssistMode>();
    public IReadOnlyList<string> LayerPalette => _editor.LayerPalette;

    public event Action<LaserLayer?>? ActiveLayerChanged;

    public LayersViewModel(
        Func<LaserDocument> getDocument,
        SelectionState selection,
        UndoRedoManager undoRedo,
        IDocumentEditor editor,
        IFeatureDialogService featureDialogs,
        Action onLayersOrCanvasChanged,
        Action? onDocumentDirty = null)
    {
        ArgumentNullException.ThrowIfNull(editor);

        _getDocument = getDocument;
        _selection = selection;
        _undoRedo = undoRedo;
        _editor = editor;
        _featureDialogs = featureDialogs;
        _onLayersOrCanvasChanged = onLayersOrCanvasChanged;
        _undoTracker = new LayerEditUndoTracker(getDocument, undoRedo, onLayersOrCanvasChanged, onDocumentDirty);
    }

    partial void OnSelectedLayerChanged(LaserLayer? value)
    {
        _undoTracker.ResetActiveEditTracking();
        ActiveLayerChanged?.Invoke(value);
    }

    public void SyncFromDocument()
    {
        _undoTracker.BeginSuppress();
        try
        {
            _undoTracker.ResetActiveEditTracking();
            _undoTracker.DetachAll();

            var doc = _getDocument();
            var prevId = SelectedLayer?.Id;
            Layers.Clear();
            foreach (var l in doc.Layers.OrderBy(l => l.Order))
            {
                _undoTracker.Attach(l);
                Layers.Add(l);
            }
            SelectedLayer = Layers.FirstOrDefault(l => l.Id == prevId) ?? Layers.FirstOrDefault();
        }
        finally
        {
            _undoTracker.EndSuppress();
        }
    }

    [RelayCommand]
    private void AddLayer()
    {
        var layer = _editor.AddLayer(_getDocument(), _undoRedo);
        SyncFromDocument();
        SelectedLayer = layer;
        _onLayersOrCanvasChanged();
    }

    [RelayCommand]
    private void DeleteLayer()
    {
        var fallback = _editor.DeleteLayer(_getDocument(), SelectedLayer, _undoRedo);
        if (fallback == null) return;
        SyncFromDocument();
        SelectedLayer = fallback;
        _onLayersOrCanvasChanged();
    }

    [RelayCommand]
    private void MoveLayerUp()
    {
        if (!_editor.MoveLayer(_getDocument(), SelectedLayer, -1, _undoRedo)) return;
        SyncFromDocument();
        _onLayersOrCanvasChanged();
    }

    [RelayCommand]
    private void MoveLayerDown()
    {
        if (!_editor.MoveLayer(_getDocument(), SelectedLayer, +1, _undoRedo)) return;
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
        if (_editor.AssignLayer(_getDocument(), _selection.SelectedIds, layerId, _undoRedo))
        {
            _onLayersOrCanvasChanged();
        }
    }

    public void AddLayerAndAssignSelected()
    {
        var doc = _getDocument();
        var layer = _editor.AddLayerAndAssignShapes(doc, _selection.SelectedIds, _undoRedo);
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
            _featureDialogs.ShowPresetsDialog(
                target,
                onApplied: () =>
                {
                    if (batchSuppressed)
                    {
                        _undoTracker.EndSuppress();
                        batchSuppressed = false;
                    }

                    SyncFromDocument();
                    _onLayersOrCanvasChanged();
                },
                onBeforeApply: () =>
                {
                    if (!batchSuppressed)
                    {
                        _undoTracker.BeginSuppress();
                        batchSuppressed = true;
                    }

                    _undoTracker.ResetActiveEditTracking();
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
                _undoTracker.EndSuppress();
            }
        }
    }

    public void Dispose() => _undoTracker.Dispose();
}
