using BeamScribe.App.Services;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Workflows;

public sealed class ShapeEditWorkflow : IShapeEditWorkflow
{
    private readonly IWorkspaceSession _session;
    private readonly IDocumentEditor _editor;
    private readonly IFeatureDialogService _featureDialogs;
    private readonly IUserPromptService _prompts;
    private List<ShapeItem> _clipboard = new();

    public bool IsBusy { get; private set; }

    public event Action? StateChanged;

    public ShapeEditWorkflow(
        IWorkspaceSession session,
        IDocumentEditor editor,
        IFeatureDialogService featureDialogs,
        IUserPromptService prompts)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(featureDialogs);
        ArgumentNullException.ThrowIfNull(prompts);

        _session = session;
        _editor = editor;
        _featureDialogs = featureDialogs;
        _prompts = prompts;
    }

    public bool CanOffsetSelected() => _editor.HasClosedGeometry(_session.Document, _session.Selection.SelectedIds);

    public void Undo()
    {
        if (!_session.UndoRedo.Undo(_session.Document)) return;
        _session.Selection.Clear();
        _session.NotifyDocumentMutated(scheduleOverlayRebuild: true);
    }

    public void Redo()
    {
        if (!_session.UndoRedo.Redo(_session.Document)) return;
        _session.Selection.Clear();
        _session.NotifyDocumentMutated(scheduleOverlayRebuild: true);
    }

    public void DeleteSelected()
    {
        if (!_editor.DeleteShapes(_session.Document, _session.Selection.SelectedIds, _session.UndoRedo)) return;
        _session.Selection.Clear();
        _session.NotifyDocumentMutated(scheduleOverlayRebuild: true);
    }

    public void CopySelected()
    {
        var selected = _session.Selection.GetSelectedShapes(_session.Document);
        if (selected.Count == 0) return;
        _clipboard = selected.Select(s => s.CloneWithNewIds()).ToList();
    }

    public void Paste()
    {
        if (_clipboard.Count == 0) return;
        _session.UndoRedo.PushCheckpoint("Paste", _session.Document);
        var pastedIds = new List<Guid>(_clipboard.Count);
        foreach (var item in _clipboard)
        {
            var copy = item.CloneWithNewIds();
            copy.TranslateWorld(10, 10);
            _session.Document.Shapes.Add(copy);
            pastedIds.Add(copy.Id);
        }
        _session.Selection.SetSelection(pastedIds);
        _session.NotifyDocumentMutated(scheduleOverlayRebuild: true);
    }

    public void DuplicateSelected()
    {
        CopySelected();
        Paste();
    }

    public void GroupSelected()
    {
        var group = _editor.GroupShapes(_session.Document, _session.Selection.SelectedIds, _session.UndoRedo);
        if (group is null) return;
        _session.Selection.SelectSingle(group.Id);
        _session.NotifyDocumentMutated(scheduleOverlayRebuild: true);
    }

    public void UngroupSelected()
    {
        var children = _editor.UngroupShapes(_session.Document, _session.Selection.SelectedIds, _session.UndoRedo);
        if (children.Count == 0) return;
        _session.Selection.SetSelection(children.Select(c => c.Id));
        _session.NotifyDocumentMutated(scheduleOverlayRebuild: true);
    }

    public async Task GridArrayAsync()
    {
        if (IsBusy || _session.Selection.SelectedIds.Count == 0) return;
        SetBusy(true);
        try
        {
            var dlg = _featureDialogs.ShowGridArrayDialog();
            if (dlg is null) return;

            var targetDocument = _session.Document;
            var selectedShapes = _editor.GetSelectedShapes(targetDocument, _session.Selection.SelectedIds);
            if (selectedShapes.Count == 0) return;

            var clonedSelection = selectedShapes.Select(s => s.CloneWithNewIds(preserveIds: true)).ToList();
            var selectionBounds = Rect2D.Empty;
            foreach (var shape in selectedShapes)
            {
                selectionBounds = selectionBounds.Union(shape.GetWorldBounds());
            }

            var created = await Task.Run(() =>
                _editor.ComputeGridArray(clonedSelection, selectionBounds, dlg.Rows, dlg.Columns, dlg.XGapMm, dlg.YGapMm));

            if (!ReferenceEquals(_session.Document, targetDocument) || created.Count == 0)
            {
                return;
            }

            _session.UndoRedo.PushCheckpoint("Grid Array", targetDocument);
            targetDocument.Shapes.AddRange(created);
            _session.Selection.AddRange(created.Select(c => c.Id));
            _session.NotifyDocumentMutated(scheduleOverlayRebuild: true);
        }
        catch (Exception ex)
        {
            _prompts.ShowError($"Failed to create grid array:\n{ex.Message}", "Grid Array Error");
        }
        finally
        {
            SetBusy(false);
        }
    }

    public async Task OffsetSelectedAsync()
    {
        if (IsBusy || !CanOffsetSelected()) return;
        SetBusy(true);
        try
        {
            var dlg = _featureDialogs.ShowOffsetDialog();
            if (dlg is null) return;

            var targetDocument = _session.Document;
            var selectedShapes = _editor.GetSelectedShapes(targetDocument, _session.Selection.SelectedIds);
            if (selectedShapes.Count == 0) return;

            var clonedSelection = selectedShapes.Select(s => s.CloneWithNewIds(preserveIds: true)).ToList();
            var validLayerIds = new HashSet<Guid>(targetDocument.Layers.Count);
            foreach (var layer in targetDocument.Layers)
            {
                validLayerIds.Add(layer.Id);
            }

            Guid defaultLayerId = targetDocument.EnsureDefaultLayer().Id;
            double curveToleranceMm = _session.ActiveMachine.CurveToleranceMm;

            var created = await Task.Run(() =>
                _editor.ComputeOffsetShapes(clonedSelection, validLayerIds, defaultLayerId, dlg.OffsetMm, dlg.CornerStyle, curveToleranceMm));

            if (!ReferenceEquals(_session.Document, targetDocument))
            {
                return;
            }

            if (created.Count == 0)
            {
                _prompts.ShowInfo(
                    "The offset distance collapsed the selected geometry completely; no new shape was created.",
                    "Offset Geometry");
                return;
            }

            _session.UndoRedo.PushCheckpoint("Offset", targetDocument);
            targetDocument.Shapes.AddRange(created);
            _session.Selection.SetSelection(created.Select(s => s.Id));
            _session.NotifyDocumentMutated(scheduleOverlayRebuild: true);
        }
        catch (Exception ex)
        {
            _prompts.ShowError($"Failed to offset geometry:\n{ex.Message}", "Offset Geometry Error");
        }
        finally
        {
            SetBusy(false);
        }
    }

    public void Align(AlignMode mode)
    {
        if (_editor.AlignShapes(_session.Document, _session.Selection.SelectedIds, mode, _session.UndoRedo))
        {
            _session.NotifyDocumentMutated(scheduleOverlayRebuild: true);
        }
    }

    public void CenterOnBed()
    {
        if (_editor.CenterOnBed(_session.Document, _session.Selection.SelectedIds, _session.ActiveMachine, _session.UndoRedo))
        {
            _session.NotifyDocumentMutated(scheduleOverlayRebuild: true);
        }
    }

    public void Flip(bool horizontal)
    {
        if (_editor.FlipShapes(_session.Document, _session.Selection.SelectedIds, horizontal, _session.UndoRedo))
        {
            _session.NotifyDocumentMutated(scheduleOverlayRebuild: true);
        }
    }

    public void Nudge(string direction, bool snapToGrid, double gridSpacingMm)
    {
        double step = snapToGrid && gridSpacingMm > 0 ? Math.Min(gridSpacingMm, 5.0) : 1.0;
        var (dx, dy) = direction switch
        {
            "L" => (-step, 0.0),
            "R" => (step, 0.0),
            "U" => (0.0, step),
            "D" => (0.0, -step),
            _ => (0.0, 0.0)
        };
        if (_editor.NudgeShapes(_session.Document, _session.Selection.SelectedIds, dx, dy, _session.UndoRedo))
        {
            _session.NotifyDocumentMutated(scheduleOverlayRebuild: true);
        }
    }

    public bool AddTextAt(Point2D worldPt, Guid? selectedLayerId)
    {
        var result = _featureDialogs.ShowTextDialog();
        if (result is null) return false;

        Guid layerId = selectedLayerId ?? _session.Document.EnsureDefaultLayer().Id;
        var textShape = new TextShape
        {
            Name = $"Text: {result.Text}",
            LayerId = layerId,
            Text = result.Text,
            FontFamily = result.FontFamily,
            FontSizeMm = result.FontSizeMm,
            IsBold = result.IsBold,
            IsItalic = result.IsItalic,
            Transform = Matrix2D.CreateTranslation(worldPt.X, worldPt.Y)
        };

        _session.UndoRedo.PushCheckpoint("Add Text", _session.Document);
        _session.Document.Shapes.Add(textShape);
        _session.Selection.SelectSingle(textShape.Id);
        _session.NotifyDocumentMutated(scheduleOverlayRebuild: true);
        return true;
    }

    private void SetBusy(bool value)
    {
        IsBusy = value;
        StateChanged?.Invoke();
    }
}
