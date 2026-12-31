using BeamScribe.Core.Models;

namespace BeamScribe.Core.Editing;

public static class LayerOperations
{
    public static IReadOnlyList<string> LayerPalette { get; } = Array.AsReadOnly(
    [
        "#DC2626", "#2563EB", "#059669", "#C25E00", "#7C3AED", "#DB2777", "#0891B2", "#111827"
    ]);

    public static bool AssignLayer(
        LaserDocument doc,
        IReadOnlyCollection<Guid> selectedIds,
        Guid layerId,
        UndoRedoManager undo)
    {
        var selected = SelectionQueryHelper.GetSelectedShapes(doc, selectedIds);
        if (selected.Count == 0) return false;

        undo.PushCheckpoint("Change Layer", doc);
        foreach (var s in selected)
        {
            AssignLayerRecursive(s, layerId);
        }
        return true;
    }

    public static LaserLayer AddLayer(LaserDocument doc, UndoRedoManager undo)
    {
        undo.PushCheckpoint("Add Layer", doc);
        return CreateAndAddLayer(doc);
    }

    public static LaserLayer AddLayerAndAssignShapes(
        LaserDocument doc,
        IReadOnlyCollection<Guid> selectedIds,
        UndoRedoManager undo)
    {
        undo.PushCheckpoint("Add Layer and Assign", doc);
        var layer = CreateAndAddLayer(doc);
        if (selectedIds.Count > 0)
        {
            foreach (var s in SelectionQueryHelper.GetSelectedShapes(doc, selectedIds))
            {
                AssignLayerRecursive(s, layer.Id);
            }
        }
        return layer;
    }

    public static LaserLayer? DeleteLayer(LaserDocument doc, LaserLayer? target, UndoRedoManager undo)
    {
        if (target == null || doc.Layers.Count <= 1) return null;
        undo.PushCheckpoint("Delete Layer", doc);
        doc.Layers.Remove(target);
        var fallback = doc.EnsureDefaultLayer();
        foreach (var s in doc.Shapes)
        {
            ReplaceLayerIdsInTree(s, target.Id, fallback.Id);
        }
        NormalizeLayerOrders(doc);
        return fallback;
    }

    public static bool MoveLayer(LaserDocument doc, LaserLayer? target, int delta, UndoRedoManager undo)
    {
        if (target == null || delta == 0) return false;
        var ordered = doc.Layers.OrderBy(l => l.Order).ToList();
        int idx = ordered.IndexOf(target);
        int swapIdx = idx + delta;
        if (idx < 0 || swapIdx < 0 || swapIdx >= ordered.Count) return false;

        undo.PushCheckpoint("Reorder Layer", doc);
        (ordered[idx], ordered[swapIdx]) = (ordered[swapIdx], ordered[idx]);
        for (int i = 0; i < ordered.Count; i++)
        {
            ordered[i].Order = i;
        }
        return true;
    }

    private static void AssignLayerRecursive(ShapeItem shape, Guid layerId)
    {
        shape.LayerId = layerId;
        if (shape is GroupShape g)
        {
            foreach (var child in g.Children)
            {
                AssignLayerRecursive(child, layerId);
            }
        }
    }

    private static LaserLayer CreateAndAddLayer(LaserDocument doc)
    {
        int order = doc.Layers.Count > 0 ? doc.Layers.Max(l => l.Order) + 1 : 0;
        var layer = new LaserLayer
        {
            Name = $"{order:00} - Layer",
            ColorHex = LayerPalette[order % LayerPalette.Count],
            Order = order
        };
        doc.Layers.Add(layer);
        return layer;
    }

    private static void NormalizeLayerOrders(LaserDocument doc)
    {
        int i = 0;
        foreach (var l in doc.Layers.OrderBy(x => x.Order))
        {
            l.Order = i++;
        }
    }

    private static void ReplaceLayerIdsInTree(ShapeItem item, Guid oldId, Guid newId)
    {
        if (item.LayerId == oldId) item.LayerId = newId;
        if (item is GroupShape g)
        {
            foreach (var c in g.Children) ReplaceLayerIdsInTree(c, oldId, newId);
        }
    }
}
