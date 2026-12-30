using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Editing;

public static class ShapeGeometryOperations
{
    public const double MaxOffsetMm = 5_000.0;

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
        => SelectionQueryHelper.GetSelectedShapes(doc, selectedIds).Any(HasClosedGeometry);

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
}
