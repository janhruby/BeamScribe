using BeamScribe.Core.Geometry;

namespace BeamScribe.Core.Models;

internal sealed class GroupSpatialIndex
{
    private const double MaxSpatialChildSizeMultiplier = 4.0;
    private const int MaxSpatialScanCells = 256;

    public Matrix2D WorldTransform;
    public long Stamp;
    public Rect2D Bounds;
    public ShapeItem[] AllChildren = [];
    public ShapeItem[] VisibleChildren = [];
    public Matrix2D[] ChildWorldTransforms = [];
    public Rect2D[] ChildBounds = [];
    public Dictionary<(int X, int Y), int[]> SpatialBuckets = [];
    public int[] LargeChildIndices = [];
    public double SpatialOriginX;
    public double SpatialOriginY;
    public double SpatialCellWidth;
    public double SpatialCellHeight;
    public int SpatialRadiusX;
    public int SpatialRadiusY;
    public bool SpatialGridEnabled;
    public bool Valid;

    public bool MatchesChildren(List<ShapeItem> children)
    {
        if (AllChildren.Length != children.Count)
        {
            return false;
        }

        for (int i = 0; i < children.Count; i++)
        {
            if (!ReferenceEquals(AllChildren[i], children[i]))
            {
                return false;
            }
        }

        return true;
    }

    public void PopulateSpatialGrid(Rect2D bounds, Rect2D[] childBounds, int visibleCount, double widthSum, double heightSum)
    {
        SpatialBuckets.Clear();
        LargeChildIndices = [];
        SpatialRadiusX = 0;
        SpatialRadiusY = 0;
        SpatialGridEnabled = false;

        if (visibleCount <= 0 ||
            !double.IsFinite(bounds.X) || !double.IsFinite(bounds.Y) ||
            !double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height) ||
            !double.IsFinite(widthSum) || !double.IsFinite(heightSum))
        {
            return;
        }

        double cellWidth = Math.Max(1.0, widthSum / visibleCount);
        double cellHeight = Math.Max(1.0, heightSum / visibleCount);
        if (!double.IsFinite(cellWidth) || cellWidth <= 0.0 ||
            !double.IsFinite(cellHeight) || cellHeight <= 0.0)
        {
            return;
        }

        double maxGridChildWidth = cellWidth * MaxSpatialChildSizeMultiplier;
        double maxGridChildHeight = cellHeight * MaxSpatialChildSizeMultiplier;
        double maxBucketWidth = 0.0;
        double maxBucketHeight = 0.0;

        var bucketLists = new Dictionary<(int X, int Y), List<int>>();
        List<int>? largeChildren = null;

        for (int i = 0; i < childBounds.Length; i++)
        {
            var cb = childBounds[i];
            if (cb.IsEmpty) continue;

            if (!double.IsFinite(cb.X) || !double.IsFinite(cb.Y) ||
                !double.IsFinite(cb.Width) || !double.IsFinite(cb.Height))
            {
                return;
            }

            if (cb.Width > maxGridChildWidth || cb.Height > maxGridChildHeight)
            {
                largeChildren ??= [];
                largeChildren.Add(i);
                continue;
            }

            double rawCx = Math.Floor(((cb.X + cb.Width * 0.5) - bounds.X) / cellWidth);
            double rawCy = Math.Floor(((cb.Y + cb.Height * 0.5) - bounds.Y) / cellHeight);
            if (!TryToInt32(rawCx, out int cx) || !TryToInt32(rawCy, out int cy))
            {
                largeChildren ??= [];
                largeChildren.Add(i);
                continue;
            }

            var key = (cx, cy);
            if (!bucketLists.TryGetValue(key, out var bucket))
            {
                bucket = [];
                bucketLists[key] = bucket;
            }
            bucket.Add(i);

            if (cb.Width > maxBucketWidth) maxBucketWidth = cb.Width;
            if (cb.Height > maxBucketHeight) maxBucketHeight = cb.Height;
        }

        if (bucketLists.Count == 0)
        {
            return;
        }

        double rawRadiusX = Math.Ceiling(maxBucketWidth / (2.0 * cellWidth)) + 1.0;
        double rawRadiusY = Math.Ceiling(maxBucketHeight / (2.0 * cellHeight)) + 1.0;
        if (!TryToInt32(rawRadiusX, out int radiusX) ||
            !TryToInt32(rawRadiusY, out int radiusY) ||
            radiusX < 0 || radiusY < 0)
        {
            return;
        }

        long baseWindowX = 2L * radiusX + 1L;
        long baseWindowY = 2L * radiusY + 1L;
        int maxBaseBudget = Math.Min(visibleCount, MaxSpatialScanCells);
        if (baseWindowX > maxBaseBudget || baseWindowY > maxBaseBudget ||
            baseWindowX * baseWindowY > maxBaseBudget)
        {
            return;
        }

        SpatialOriginX = bounds.X;
        SpatialOriginY = bounds.Y;
        SpatialCellWidth = cellWidth;
        SpatialCellHeight = cellHeight;
        SpatialRadiusX = radiusX;
        SpatialRadiusY = radiusY;
        LargeChildIndices = largeChildren != null ? [.. largeChildren] : [];
        foreach (var bucket in bucketLists)
        {
            SpatialBuckets[bucket.Key] = [.. bucket.Value];
        }
        SpatialGridEnabled = true;
    }

    public bool HitTest(Point2D worldPoint, double toleranceMm)
    {
        double px = worldPoint.X;
        double py = worldPoint.Y;

        if (SpatialGridEnabled &&
            TryComputeSpatialWindow(px, SpatialOriginX, SpatialCellWidth, SpatialRadiusX, toleranceMm, out int minCx, out int maxCx, out long spanX) &&
            TryComputeSpatialWindow(py, SpatialOriginY, SpatialCellHeight, SpatialRadiusY, toleranceMm, out int minCy, out int maxCy, out long spanY))
        {
            int scanBudget = Math.Min(VisibleChildren.Length, MaxSpatialScanCells);
            if (spanX <= scanBudget && spanY <= scanBudget && spanX * spanY <= scanBudget)
            {
                for (int li = 0; li < LargeChildIndices.Length; li++)
                {
                    if (HitTestChildAt(LargeChildIndices[li], worldPoint, px, py, toleranceMm))
                    {
                        return true;
                    }
                }

                for (long cy = minCy; cy <= maxCy; cy++)
                {
                    for (long cx = minCx; cx <= maxCx; cx++)
                    {
                        if (!SpatialBuckets.TryGetValue(((int)cx, (int)cy), out var candidates)) continue;
                        for (int ci = 0; ci < candidates.Length; ci++)
                        {
                            if (HitTestChildAt(candidates[ci], worldPoint, px, py, toleranceMm))
                            {
                                return true;
                            }
                        }
                    }
                }

                return false;
            }
        }

        for (int i = 0; i < VisibleChildren.Length; i++)
        {
            if (HitTestChildAt(i, worldPoint, px, py, toleranceMm))
            {
                return true;
            }
        }

        return false;
    }

    private bool HitTestChildAt(int index, Point2D worldPoint, double px, double py, double toleranceMm)
    {
        var cb = ChildBounds[index];
        if (cb.IsEmpty ||
            px < cb.X - toleranceMm || px > cb.X + cb.Width + toleranceMm ||
            py < cb.Y - toleranceMm || py > cb.Y + cb.Height + toleranceMm)
        {
            return false;
        }

        return VisibleChildren[index].HitTestWithTransform(worldPoint, toleranceMm, ChildWorldTransforms[index]);
    }

    private static bool TryToInt32(double value, out int result)
    {
        if (double.IsFinite(value) && value >= int.MinValue && value <= int.MaxValue)
        {
            result = (int)value;
            return true;
        }

        result = 0;
        return false;
    }

    private static bool TryComputeSpatialWindow(
        double worldCoord,
        double origin,
        double cellSize,
        int baseRadius,
        double toleranceMm,
        out int minCell,
        out int maxCell,
        out long cellSpan)
    {
        minCell = 0;
        maxCell = 0;
        cellSpan = 0;

        if (!double.IsFinite(worldCoord) || !double.IsFinite(origin) || !double.IsFinite(cellSize) || cellSize <= 0.0 ||
            !double.IsFinite(toleranceMm) || toleranceMm < 0.0)
        {
            return false;
        }

        double rawQueryCell = Math.Floor((worldCoord - origin) / cellSize);
        double rawTolCells = Math.Ceiling(toleranceMm / cellSize);
        if (!double.IsFinite(rawQueryCell) || !double.IsFinite(rawTolCells))
        {
            return false;
        }

        double rawRadius = baseRadius + rawTolCells;
        double rawMin = rawQueryCell - rawRadius;
        double rawMax = rawQueryCell + rawRadius;
        if (!TryToInt32(rawMin, out minCell) || !TryToInt32(rawMax, out maxCell))
        {
            return false;
        }

        cellSpan = (long)maxCell - minCell + 1L;
        return cellSpan > 0;
    }
}
