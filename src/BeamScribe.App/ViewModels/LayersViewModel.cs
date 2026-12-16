using System;
using System.Collections.ObjectModel;
using System.Linq;
using BeamScribe.App.Services;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeamScribe.App.ViewModels;

public partial class LayersViewModel : ObservableObject
{
    private readonly Func<LaserDocument> _getDocument;
    private readonly SelectionState _selection;
    private readonly UndoRedoManager _undoRedo;
    private readonly JsonStore _store;
    private readonly IDialogService _dialogs;
    private readonly Action _onLayersOrCanvasChanged;
    private bool _editCheckpointOpen;

    public ObservableCollection<LaserLayer> Layers { get; } = new();

    [ObservableProperty] public partial LaserLayer? SelectedLayer { get; set; }

    public Array OperationModes => Enum.GetValues<LaserOperationMode>();
    public string[] LayerPalette { get; } =
    {
        "#DC2626", "#2563EB", "#059669", "#D97706", "#7C3AED", "#DB2777", "#0891B2", "#111827"
    };

    public event Action<LaserLayer?>? ActiveLayerChanged;

    public LayersViewModel(
        Func<LaserDocument> getDocument,
        SelectionState selection,
        UndoRedoManager undoRedo,
        JsonStore store,
        IDialogService dialogs,
        Action onLayersOrCanvasChanged)
    {
        _getDocument = getDocument;
        _selection = selection;
        _undoRedo = undoRedo;
        _store = store;
        _dialogs = dialogs;
        _onLayersOrCanvasChanged = onLayersOrCanvasChanged;
    }

    partial void OnSelectedLayerChanged(LaserLayer? value)
    {
        _editCheckpointOpen = false;
        ActiveLayerChanged?.Invoke(value);
    }

    public void SyncFromDocument()
    {
        var doc = _getDocument();
        var prevId = SelectedLayer?.Id;
        Layers.Clear();
        foreach (var l in doc.Layers.OrderBy(l => l.Order))
        {
            Layers.Add(l);
        }
        SelectedLayer = Layers.FirstOrDefault(l => l.Id == prevId) ?? Layers.FirstOrDefault();
    }

    public void BeginLayerEditCheckpoint()
    {
        if (_editCheckpointOpen || SelectedLayer == null) return;
        _undoRedo.PushCheckpoint($"Edit Layer {SelectedLayer.Name}", _getDocument());
        _editCheckpointOpen = true;
    }

    public void CommitLayerEdit()
    {
        _editCheckpointOpen = false;
        _onLayersOrCanvasChanged();
    }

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
        var layer = DocumentEditor.AddLayer(doc, _undoRedo);
        if (_selection.SelectedIds.Count > 0)
        {
            DocumentEditor.AssignLayer(doc, _selection.SelectedIds, layer.Id, _undoRedo);
        }
        SyncFromDocument();
        SelectedLayer = layer;
        _onLayersOrCanvasChanged();
    }

    [RelayCommand]
    private void OpenPresetsLibrary()
    {
        var doc = _getDocument();
        var target = SelectedLayer;
        _dialogs.ShowPresetsDialog(
            _store,
            target,
            onApplied: () =>
            {
                SyncFromDocument();
                _onLayersOrCanvasChanged();
            },
            onBeforeApply: () =>
            {
                if (target != null)
                {
                    _undoRedo.PushCheckpoint($"Apply Preset to {target.Name}", doc);
                }
            });
    }
}
