using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Editing;

public static class SelectionQueryHelper
{
    public static List<ShapeItem> GetSelectedShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds)
    {
        int targetCount = selectedIds.Count;
        if (targetCount == 0 || doc.Shapes.Count == 0) return [];

        var shapes = doc.Shapes;
        var result = new List<ShapeItem>(Math.Min(targetCount, shapes.Count));
        var hashSet = selectedIds as HashSet<Guid>;
        var readOnlySet = hashSet is null ? selectedIds as IReadOnlySet<Guid> : null;

        for (int i = 0; i < shapes.Count; i++)
        {
            var s = shapes[i];
            if (!ContainsId(selectedIds, hashSet, readOnlySet, s.Id)) continue;
            result.Add(s);
            if (result.Count == targetCount) break;
        }

        return result;
    }

    public static SelectionSummary GetSelectionSummary(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds)
    {
        int targetCount = selectedIds.Count;
        if (targetCount == 0 || doc.Shapes.Count == 0)
        {
            return new SelectionSummary(Rect2D.Empty, HasUnlockedShape: false, MatchedCount: 0);
        }

        var shapes = doc.Shapes;
        var hashSet = selectedIds as HashSet<Guid>;
        var readOnlySet = hashSet is null ? selectedIds as IReadOnlySet<Guid> : null;
        var bounds = Rect2D.Empty;
        bool hasUnlocked = false;
        int matched = 0;

        for (int i = 0; i < shapes.Count; i++)
        {
            var s = shapes[i];
            if (!ContainsId(selectedIds, hashSet, readOnlySet, s.Id)) continue;

            bounds = bounds.Union(s.GetWorldBounds());
            if (!s.IsLocked) hasUnlocked = true;
            if (++matched == targetCount) break;
        }

        return new SelectionSummary(bounds, hasUnlocked, matched);
    }

    public static Rect2D GetSelectionBounds(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds)
        => GetSelectionSummary(doc, selectedIds).Bounds;

    private static bool ContainsId(
        IReadOnlyCollection<Guid> selectedIds,
        HashSet<Guid>? hashSet,
        IReadOnlySet<Guid>? readOnlySet,
        Guid id)
    {
        if (hashSet is not null) return hashSet.Contains(id);
        if (readOnlySet is not null) return readOnlySet.Contains(id);
        return selectedIds.Contains(id);
    }
}
