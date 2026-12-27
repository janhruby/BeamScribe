using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Editing;

public enum AlignMode
{
    Left,
    CenterX,
    Right,
    Top,
    CenterY,
    Bottom
}

public readonly record struct SelectionSummary(Rect2D Bounds, bool HasUnlockedShape, int MatchedCount);

public static class DocumentEditor
{
    public const double MaxOffsetMm = 5_000.0;

    public static IReadOnlyList<string> LayerPalette { get; } = Array.AsReadOnly(new[]
    {
        "#DC2626", "#2563EB", "#059669", "#C25E00", "#7C3AED", "#DB2777", "#0891B2", "#111827"
    });

    public static List<ShapeItem> GetSelectedShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds)
    {
        int targetCount = selectedIds.Count;
        if (targetCount == 0) return new List<ShapeItem>();

        var shapes = doc.Shapes;
        int shapeCount = shapes.Count;
        if (shapeCount == 0) return new List<ShapeItem>();

        var result = new List<ShapeItem>(Math.Min(targetCount, shapeCount));
        if (selectedIds is HashSet<Guid> hashSet)
        {
            for (int i = 0; i < shapeCount; i++)
            {
                var s = shapes[i];
                if (!hashSet.Contains(s.Id)) continue;
                result.Add(s);
                if (result.Count == targetCount) break;
            }
        }
        else if (selectedIds is IReadOnlySet<Guid> readOnlySet)
        {
            for (int i = 0; i < shapeCount; i++)
            {
                var s = shapes[i];
                if (!readOnlySet.Contains(s.Id)) continue;
                result.Add(s);
                if (result.Count == targetCount) break;
            }
        }
        else
        {
            for (int i = 0; i < shapeCount; i++)
            {
                var s = shapes[i];
                if (!selectedIds.Contains(s.Id)) continue;
                result.Add(s);
                if (result.Count == targetCount) break;
            }
        }

        return result;
    }

    public static SelectionSummary GetSelectionSummary(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds)
    {
        int targetCount = selectedIds.Count;
        if (targetCount == 0) return new SelectionSummary(Rect2D.Empty, HasUnlockedShape: false, MatchedCount: 0);

        var shapes = doc.Shapes;
        int shapeCount = shapes.Count;
        if (shapeCount == 0) return new SelectionSummary(Rect2D.Empty, HasUnlockedShape: false, MatchedCount: 0);

        var bounds = Rect2D.Empty;
        bool hasUnlocked = false;
        int matched = 0;

        if (selectedIds is HashSet<Guid> hashSet)
        {
            for (int i = 0; i < shapeCount; i++)
            {
                var s = shapes[i];
                if (!hashSet.Contains(s.Id)) continue;

                bounds = bounds.Union(s.GetWorldBounds());
                if (!s.IsLocked) hasUnlocked = true;
                if (++matched == targetCount) break;
            }
        }
        else if (selectedIds is IReadOnlySet<Guid> readOnlySet)
        {
            for (int i = 0; i < shapeCount; i++)
            {
                var s = shapes[i];
                if (!readOnlySet.Contains(s.Id)) continue;

                bounds = bounds.Union(s.GetWorldBounds());
                if (!s.IsLocked) hasUnlocked = true;
                if (++matched == targetCount) break;
            }
        }
        else
        {
            for (int i = 0; i < shapeCount; i++)
            {
                var s = shapes[i];
                if (!selectedIds.Contains(s.Id)) continue;

                bounds = bounds.Union(s.GetWorldBounds());
                if (!s.IsLocked) hasUnlocked = true;
                if (++matched == targetCount) break;
            }
        }

        return new SelectionSummary(bounds, hasUnlocked, matched);
    }

    public static Rect2D GetSelectionBounds(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds)
        => GetSelectionSummary(doc, selectedIds).Bounds;

    public static bool DeleteShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, UndoRedoManager undo)
    {
        if (selectedIds.Count == 0) return false;
        undo.PushCheckpoint("Delete", doc);
        doc.Shapes.RemoveAll(s => selectedIds.Contains(s.Id));
        return true;
    }

    public static GroupShape? GroupShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, UndoRedoManager undo)
    {
        var selected = GetSelectedShapes(doc, selectedIds);
        if (selected.Count < 2) return null;

        undo.PushCheckpoint("Group", doc);
        doc.Shapes.RemoveAll(s => selectedIds.Contains(s.Id));
        var group = new GroupShape
        {
            Name = "Group",
            LayerId = selected[0].LayerId,
            Children = selected
        };
        doc.Shapes.Add(group);
        return group;
    }

    public static List<ShapeItem> UngroupShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, UndoRedoManager undo)
    {
        var groups = GetSelectedShapes(doc, selectedIds).OfType<GroupShape>().ToList();
        var result = new List<ShapeItem>();
        if (groups.Count == 0) return result;

        undo.PushCheckpoint("Ungroup", doc);
        foreach (var g in groups)
        {
            int idx = doc.Shapes.IndexOf(g);
            var children = g.DetachChildrenWithBakedTransform();
            doc.Shapes.Remove(g);
            if (idx >= 0 && idx <= doc.Shapes.Count)
                doc.Shapes.InsertRange(idx, children);
            else
                doc.Shapes.AddRange(children);
            result.AddRange(children);
        }
        return result;
    }

    public static bool HasClosedGeometry(ShapeItem shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        if (!shape.IsVisible) return false;

        return shape switch
        {
            LineShape => false,
            RectangleShape => true,
            EllipseShape => true,
            PathShape path => path.SubPaths.Any(p => p.IsClosed && p.Points.Count >= 3),
            TextShape text => text.GetLocalPolylines().Any(p => p.IsClosed && p.Points.Count >= 3),
            GroupShape group => group.Children.Any(HasClosedGeometry),
            _ => shape.GetLocalPolylines().Any(p => p.IsClosed && p.Points.Count >= 3)
        };
    }

    public static bool HasClosedGeometry(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds)
        => GetSelectedShapes(doc, selectedIds).Any(HasClosedGeometry);

    public static List<ShapeItem> ComputeOffsetShapes(
        IReadOnlyList<ShapeItem> selectedShapes,
        IReadOnlySet<Guid> validLayerIds,
        Guid defaultLayerId,
        double offsetMm,
        OffsetCornerStyle cornerStyle = OffsetCornerStyle.Round,
        double curveToleranceMm = MachineProfileLimits.DefaultCurveToleranceMm)
    {
        ArgumentNullException.ThrowIfNull(selectedShapes);
        ArgumentNullException.ThrowIfNull(validLayerIds);

        var created = new List<ShapeItem>();
        if (!double.IsFinite(offsetMm) || Math.Abs(offsetMm) < 1e-4 || Math.Abs(offsetMm) > MaxOffsetMm)
        {
            return created;
        }

        if (selectedShapes.Count == 0) return created;

        double tol = MachineProfileLimits.ClampCurveToleranceMm(curveToleranceMm);

        foreach (var shape in selectedShapes)
        {
            if (!shape.IsVisible) continue;

            var closedPolys = shape.GetCachedWorldPolylines(shape.Transform, tol)
                .Where(p => p.IsClosed && p.Points.Count >= 3)
                .ToList();
            if (closedPolys.Count == 0) continue;

            var offsetPolys = Clipper2Helper.OffsetClosedPolylines(closedPolys, offsetMm, cornerStyle, tol);
            if (offsetPolys.Count == 0) continue;

            Guid layerId = ResolveOffsetLayerId(shape, validLayerIds, defaultLayerId);
            string baseName = string.IsNullOrWhiteSpace(shape.Name) ? "Shape" : shape.Name;
            created.Add(new PathShape
            {
                Name = $"{baseName} (Offset)",
                LayerId = layerId,
                Transform = Matrix2D.Identity,
                SubPaths = offsetPolys
            });
        }

        return created;
    }

    public static List<ShapeItem> OffsetShapes(
        LaserDocument doc,
        IReadOnlyCollection<Guid> selectedIds,
        double offsetMm,
        UndoRedoManager undo,
        OffsetCornerStyle cornerStyle = OffsetCornerStyle.Round,
        double curveToleranceMm = MachineProfileLimits.DefaultCurveToleranceMm)
    {
        if (!double.IsFinite(offsetMm) || Math.Abs(offsetMm) < 1e-4 || Math.Abs(offsetMm) > MaxOffsetMm)
        {
            return new List<ShapeItem>();
        }

        var selected = GetSelectedShapes(doc, selectedIds);
        if (selected.Count == 0) return new List<ShapeItem>();

        var validLayerIds = new HashSet<Guid>(doc.Layers.Count);
        foreach (var layer in doc.Layers)
        {
            validLayerIds.Add(layer.Id);
        }

        Guid defaultLayerId = doc.Layers.Count > 0 ? doc.Layers[0].Id : Guid.Empty;
        var created = ComputeOffsetShapes(selected, validLayerIds, defaultLayerId, offsetMm, cornerStyle, curveToleranceMm);
        if (created.Count == 0) return created;

        if (defaultLayerId == Guid.Empty)
        {
            Guid fallbackLayerId = doc.EnsureDefaultLayer().Id;
            foreach (var item in created)
            {
                if (item.LayerId == Guid.Empty)
                {
                    item.LayerId = fallbackLayerId;
                }
            }
        }

        undo.PushCheckpoint("Offset", doc);
        doc.Shapes.AddRange(created);
        return created;
    }

    private static Guid ResolveOffsetLayerId(ShapeItem shape, IReadOnlySet<Guid> validLayerIds, Guid defaultLayerId)
    {
        if (shape.LayerId != Guid.Empty && validLayerIds.Contains(shape.LayerId))
        {
            return shape.LayerId;
        }

        return FindFirstValidLeafLayerId(shape, validLayerIds) ?? defaultLayerId;
    }

    private static Guid? FindFirstValidLeafLayerId(ShapeItem shape, IReadOnlySet<Guid> validLayerIds)
    {
        if (shape is GroupShape group)
        {
            foreach (var child in group.Children)
            {
                if (!child.IsVisible) continue;
                var resolved = FindFirstValidLeafLayerId(child, validLayerIds);
                if (resolved.HasValue)
                {
                    return resolved;
                }
            }

            return null;
        }

        return shape.LayerId != Guid.Empty && validLayerIds.Contains(shape.LayerId)
            ? shape.LayerId
            : null;
    }

    public static List<ShapeItem> ComputeGridArray(
        IReadOnlyList<ShapeItem> selectedShapes,
        Rect2D selectionBounds,
        int rows,
        int columns,
        double xGapMm,
        double yGapMm)
    {
        ArgumentNullException.ThrowIfNull(selectedShapes);

        var created = new List<ShapeItem>();
        if (selectedShapes.Count == 0 || rows < 1 || columns < 1) return created;

        int totalCopies = checked(((rows * columns) - 1) * selectedShapes.Count);
        if (totalCopies == 0) return created;

        created.Capacity = totalCopies;
        double stepX = selectionBounds.Width + xGapMm;
        double stepY = selectionBounds.Height + yGapMm;

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < columns; c++)
            {
                if (r == 0 && c == 0) continue;
                double dx = c * stepX;
                double dy = r * stepY;
                foreach (var src in selectedShapes)
                {
                    var copy = src.CloneWithNewIds();
                    copy.TranslateWorld(dx, dy);
                    created.Add(copy);
                }
            }
        }

        return created;
    }

    public static List<ShapeItem> CreateGridArray(
        LaserDocument doc,
        IReadOnlyCollection<Guid> selectedIds,
        int rows,
        int columns,
        double xGapMm,
        double yGapMm,
        UndoRedoManager undo)
    {
        var selected = GetSelectedShapes(doc, selectedIds);
        if (selected.Count == 0 || rows < 1 || columns < 1) return new List<ShapeItem>();

        var bounds = GetSelectionBounds(doc, selectedIds);
        var created = ComputeGridArray(selected, bounds, rows, columns, xGapMm, yGapMm);
        if (created.Count == 0) return created;

        undo.PushCheckpoint("Grid Array", doc);
        doc.Shapes.AddRange(created);
        return created;
    }

    public static bool AlignShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, AlignMode mode, UndoRedoManager undo)
    {
        var selected = GetSelectedShapes(doc, selectedIds);
        if (selected.Count < 2) return false;

        var selBounds = GetSelectionBounds(doc, selectedIds);
        undo.PushCheckpoint("Align", doc);

        foreach (var s in selected)
        {
            var sb = s.GetWorldBounds();
            if (sb.IsEmpty) continue;

            var (dx, dy) = mode switch
            {
                AlignMode.Left => (selBounds.MinX - sb.MinX, 0.0),
                AlignMode.Right => (selBounds.MaxX - sb.MaxX, 0.0),
                AlignMode.CenterX => (selBounds.Center.X - sb.Center.X, 0.0),
                AlignMode.Top => (0.0, selBounds.MaxY - sb.MaxY),
                AlignMode.Bottom => (0.0, selBounds.MinY - sb.MinY),
                AlignMode.CenterY => (0.0, selBounds.Center.Y - sb.Center.Y),
                _ => (0.0, 0.0)
            };

            if (Math.Abs(dx) > 1e-6 || Math.Abs(dy) > 1e-6)
            {
                s.TranslateWorld(dx, dy);
            }
        }
        return true;
    }

    public static bool CenterOnBed(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, MachineProfile machine, UndoRedoManager undo)
    {
        var selected = GetSelectedShapes(doc, selectedIds);
        if (selected.Count == 0) return false;

        var b = GetSelectionBounds(doc, selectedIds);
        if (b.IsEmpty) return false;

        double dx = machine.WorkAreaWidthMm * 0.5 - b.Center.X;
        double dy = machine.WorkAreaHeightMm * 0.5 - b.Center.Y;
        undo.PushCheckpoint("Center on Bed", doc);
        foreach (var s in selected) s.TranslateWorld(dx, dy);
        return true;
    }

    public static bool FlipShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, bool horizontal, UndoRedoManager undo)
    {
        var selected = GetSelectedShapes(doc, selectedIds);
        if (selected.Count == 0) return false;

        var center = GetSelectionBounds(doc, selectedIds).Center;
        undo.PushCheckpoint(horizontal ? "Flip Horizontal" : "Flip Vertical", doc);
        foreach (var s in selected)
        {
            if (horizontal) s.FlipHorizontal(center.X);
            else s.FlipVertical(center.Y);
        }
        return true;
    }

    public static bool NudgeShapes(LaserDocument doc, IReadOnlyCollection<Guid> selectedIds, double dx, double dy, UndoRedoManager undo)
    {
        var selected = GetSelectedShapes(doc, selectedIds);
        if (selected.Count == 0 || (Math.Abs(dx) < 1e-6 && Math.Abs(dy) < 1e-6)) return false;

        undo.PushCheckpoint("Nudge", doc);
        foreach (var s in selected) s.TranslateWorld(dx, dy);
        return true;
    }

    public static bool ApplyNumericTransform(
        LaserDocument doc,
        IReadOnlyCollection<Guid> selectedIds,
        AnchorPoint anchor,
        double targetX,
        double targetY,
        double targetW,
        double targetH,
        UndoRedoManager undo)
    {
        var selected = GetSelectedShapes(doc, selectedIds);
        if (selected.Count == 0) return false;

        targetW = Math.Max(0.1, targetW);
        targetH = Math.Max(0.1, targetH);

        var curBounds = GetSelectionBounds(doc, selectedIds);
        if (curBounds.IsEmpty) return false;

        undo.PushCheckpoint("Numeric Transform", doc);

        if (Math.Abs(targetW - curBounds.Width) > 1e-3 || Math.Abs(targetH - curBounds.Height) > 1e-3)
        {
            if (selected.Count == 1)
            {
                selected[0].ScaleAroundAnchor(anchor, targetW, targetH);
            }
            else
            {
                var anchorPt = curBounds.GetAnchorPoint(anchor);
                double sx = targetW / Math.Max(curBounds.Width, 1e-4);
                double sy = targetH / Math.Max(curBounds.Height, 1e-4);
                var scaleMat = Matrix2D.CreateScale(sx, sy, anchorPt.X, anchorPt.Y);
                foreach (var s in selected)
                {
                    s.Transform = Matrix2D.Multiply(scaleMat, s.Transform);
                }
            }
        }

        var newBounds = GetSelectionBounds(doc, selectedIds);
        var curAnchor = newBounds.GetAnchorPoint(anchor);
        double dx = targetX - curAnchor.X;
        double dy = targetY - curAnchor.Y;
        if (Math.Abs(dx) > 1e-4 || Math.Abs(dy) > 1e-4)
        {
            foreach (var s in selected)
            {
                s.TranslateWorld(dx, dy);
            }
        }

        return true;
    }

    public static bool ApplyNumericRotation(
        LaserDocument doc,
        IReadOnlyCollection<Guid> selectedIds,
        double targetDeg,
        UndoRedoManager undo)
    {
        var selected = GetSelectedShapes(doc, selectedIds);
        if (selected.Count == 0) return false;

        undo.PushCheckpoint("Rotate", doc);
        if (selected.Count == 1)
        {
            double currentDeg = selected[0].Transform.GetRotationDegrees();
            selected[0].RotateAroundCenter(targetDeg - currentDeg);
        }
        else
        {
            var center = GetSelectionBounds(doc, selectedIds).Center;
            var rot = Matrix2D.CreateRotationDegrees(targetDeg, center.X, center.Y);
            foreach (var s in selected)
            {
                s.Transform = Matrix2D.Multiply(rot, s.Transform);
            }
        }
        return true;
    }

    public static bool ApplyCornerRadius(
        LaserDocument doc,
        IReadOnlyCollection<Guid> selectedIds,
        double radius,
        UndoRedoManager undo)
    {
        var selected = GetSelectedShapes(doc, selectedIds);
        if (selected.Count != 1 || selected[0] is not RectangleShape rect) return false;

        undo.PushCheckpoint("Corner Radius", doc);
        rect.CornerRadius = Math.Clamp(radius, 0, Math.Min(rect.LocalWidth, rect.LocalHeight) * 0.5);
        return true;
    }

    public static bool AssignLayer(
        LaserDocument doc,
        IReadOnlyCollection<Guid> selectedIds,
        Guid layerId,
        UndoRedoManager undo)
    {
        var selected = GetSelectedShapes(doc, selectedIds);
        if (selected.Count == 0) return false;

        undo.PushCheckpoint("Change Layer", doc);
        foreach (var s in selected)
        {
            AssignLayerRecursive(s, layerId);
        }
        return true;
    }

    private static void AssignLayerRecursive(ShapeItem shape, Guid layerId)
    {
        shape.LayerId = layerId;
        if (shape is GroupShape g)
        {
            foreach (var child in g.Children)
                AssignLayerRecursive(child, layerId);
        }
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
            foreach (var s in GetSelectedShapes(doc, selectedIds))
            {
                AssignLayerRecursive(s, layer.Id);
            }
        }
        return layer;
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
