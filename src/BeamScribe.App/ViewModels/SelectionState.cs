using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.App.ViewModels;

public sealed class SelectionState
{
    public HashSet<Guid> SelectedIds { get; } = new();

    public event Action? Changed;

    public void Clear()
    {
        if (SelectedIds.Count == 0) return;
        SelectedIds.Clear();
        Changed?.Invoke();
    }

    public void SelectSingle(Guid id)
    {
        if (SelectedIds.Count == 1 && SelectedIds.Contains(id)) return;
        SelectedIds.Clear();
        SelectedIds.Add(id);
        Changed?.Invoke();
    }

    public void Toggle(Guid id)
    {
        if (!SelectedIds.Remove(id))
            SelectedIds.Add(id);
        Changed?.Invoke();
    }

    public void SetSelection(IEnumerable<Guid> ids)
    {
        SelectedIds.Clear();
        foreach (var id in ids) SelectedIds.Add(id);
        Changed?.Invoke();
    }

    public void AddRange(IEnumerable<Guid> ids)
    {
        bool any = false;
        foreach (var id in ids)
        {
            if (SelectedIds.Add(id)) any = true;
        }
        if (any) Changed?.Invoke();
    }

    public List<ShapeItem> GetSelectedShapes(LaserDocument doc) => SelectionQueryHelper.GetSelectedShapes(doc, SelectedIds);

    public Rect2D GetSelectionBounds(LaserDocument doc) => SelectionQueryHelper.GetSelectionBounds(doc, SelectedIds);

    public SelectionSummary GetSelectionSummary(LaserDocument doc) => SelectionQueryHelper.GetSelectionSummary(doc, SelectedIds);
}
