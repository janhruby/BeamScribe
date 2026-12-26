using System.Globalization;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Import;

public static class ImportValidator
{
    private const int MaxSegmentsForDuplicateScan = 50_000;
    private const int MaxOpenPolysForCrossGapScan = 400;
    private const double MinSegmentLengthMm = 0.05;
    private const double DuplicateQuantizeScale = 50.0; // 0.02 mm grid
    private const double MaxNearClosedGapMm = 1.5;

    public static void Validate(
        ImportResult result,
        LaserDocument document,
        ImportOptions options,
        string fileFormat,
        string detectedUnits,
        int autoJoinedCount = 0,
        int degenerateEntityCount = 0)
    {
        var summary = result.Summary;
        summary.FileFormat = fileFormat;
        summary.DetectedUnits = detectedUnits;
        summary.AutoJoinedCount = autoJoinedCount;

        var shapeItems = CollectShapes(result.RootGroup);
        summary.ShapeCount = shapeItems.Count;

        var bounds = Rect2D.Empty;
        var allPolys = new List<(Guid LayerId, Polyline2D Poly)>();
        int subPathCount = 0;
        int closedCount = 0;
        int openCount = 0;
        int totalVertices = 0;

        foreach (var item in shapeItems)
        {
            var polylines = item.GetCachedWorldPolylines(item.Transform, options.CurveToleranceMm);
            bounds = bounds.Union(item.GetWorldBounds(options.CurveToleranceMm));
            for (int i = 0; i < polylines.Count; i++)
            {
                var poly = polylines[i];
                subPathCount++;
                totalVertices += poly.Points.Count;
                if (poly.IsClosed) closedCount++;
                else openCount++;
                allPolys.Add((item.LayerId, poly));
            }
        }

        summary.SubPathCount = subPathCount;
        summary.ClosedPathCount = closedCount;
        summary.OpenPathCount = openCount;
        summary.TotalVertices = totalVertices;
        summary.BoundsWidthMm = bounds.IsEmpty ? 0 : bounds.Width;
        summary.BoundsHeightMm = bounds.IsEmpty ? 0 : bounds.Height;

        if (degenerateEntityCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "DEGENERATE_GEOMETRY",
                "Degenerate or zero-size entities skipped",
                $"{degenerateEntityCount} entity/entities had zero length, zero radius, fewer than 2 points, or invalid coordinates.",
                "Remove stray zero-length nodes or degenerate objects and simplify curves before exporting.",
                degenerateEntityCount));
        }

        if (!result.HasGeometry)
        {
            if (!result.HasErrors)
            {
                result.AddIssue(new ImportIssue(
                    ImportIssueSeverity.Error,
                    "EMPTY_GEOMETRY",
                    "No vector geometry found",
                    "The file parsed cleanly, but it produced zero vector paths.",
                    "Ensure the design contains visible vector curves (not raster images, hidden layers, or live DXF text). In Affinity Designer, select objects -> Layer -> Convert to Curves (Ctrl+Enter) and check Export -> SVG -> Rasterize: Nothing."));
            }
            return;
        }

        if (options.WorkAreaWidthMm is > 0 and var bedW &&
            options.WorkAreaHeightMm is > 0 and var bedH &&
            (bounds.Width > bedW + 0.5 || bounds.Height > bedH + 0.5))
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "EXCEEDS_WORK_AREA",
                "Design exceeds machine work area",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Imported bounds are {0:0.#} x {1:0.#} mm, which exceeds the active machine bed ({2:0.#} x {3:0.#} mm).",
                    bounds.Width, bounds.Height, bedW, bedH),
                "Check document units (mm vs inches/meters/px). In Affinity Designer, avoid unitless DXF exports or uncheck \"Set ViewBox\" and set Raster DPI = 96 when exporting SVG; or scale the group down in BeamScribe's Transform Bar."));
        }

        if (bounds.Width < 1.0 && bounds.Height < 1.0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "TINY_GEOMETRY",
                "Imported design is smaller than 1 mm",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Imported bounds are only {0:0.###} x {1:0.###} mm.",
                    bounds.Width, bounds.Height),
                "Likely an inch/meter-to-millimeter unit mismatch. Design 1:1 in millimeters, verify DXF $INSUNITS is set to Millimeters, or export SVG with physical mm dimensions."));
        }

        CheckDuplicateSegmentsAndDensity(result, allPolys);
        CheckNearClosedGaps(result, allPolys, options.JoinToleranceMm);
        CheckOpenPathsOnFill(result, document, allPolys);
    }

    private static List<ShapeItem> CollectShapes(GroupShape root)
    {
        var list = new List<ShapeItem>();
        foreach (var child in root.Children)
        {
            if (child is GroupShape nested)
            {
                list.AddRange(CollectShapes(nested));
            }
            else
            {
                list.Add(child);
            }
        }
        return list;
    }

    private static void CheckDuplicateSegmentsAndDensity(
        ImportResult result,
        List<(Guid LayerId, Polyline2D Poly)> allPolys)
    {
        var seenSegments = new HashSet<(long, long, long, long)>();
        int duplicateCount = 0;
        int scannedSegments = 0;
        int totalSegments = 0;
        double totalLengthMm = 0;

        foreach (var (_, poly) in allPolys)
        {
            int count = poly.Points.Count;
            if (count < 2) continue;

            int segCount = poly.IsClosed ? count : count - 1;
            for (int i = 0; i < segCount; i++)
            {
                var p1 = poly.Points[i];
                var p2 = poly.Points[(i + 1) % count];
                double len = p1.DistanceTo(p2);
                totalSegments++;
                totalLengthMm += len;

                if (scannedSegments < MaxSegmentsForDuplicateScan && len >= MinSegmentLengthMm)
                {
                    scannedSegments++;
                    var key = CanonicalSegmentKey(p1, p2);
                    if (!seenSegments.Add(key))
                    {
                        duplicateCount++;
                    }
                }
            }
        }

        if (duplicateCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "DUPLICATE_SEGMENTS",
                "Overlapping or duplicate cut segments detected",
                $"{duplicateCount} duplicate segment(s) overlap within 0.02 mm, which causes the laser to double-burn the same line.",
                "Remove stacked duplicate shapes or double outlines before export. In Affinity Designer, use a single hairline stroke (do not use Expand Stroke on cut lines) and check Layers for accidental copies. In AutoCAD/QCAD, run OVERKILL.",
                duplicateCount));
        }

        double avgSegMm = totalSegments > 0 ? totalLengthMm / totalSegments : 0;
        int totalVertices = result.Summary.TotalVertices;
        if (totalVertices >= 4000 || (totalSegments >= 500 && avgSegMm < 0.08 && totalVertices >= 1000))
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "HIGH_VERTEX_DENSITY",
                "Very dense polyline geometry may slow cutting",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Imported paths contain {0:N0} vertices across {1:N0} segments (avg segment {2:0.###} mm).",
                    totalVertices, totalSegments, avgSegMm),
                "Affinity Designer often converts smooth Bezier curves into dense, jagged polylines when exporting DXF, which slows GRBL streaming and can cause burn marks. Export as SVG (96 DPI, Export text as curves) instead of DXF, or simplify nodes (Affinity: Node Tool -> Smooth Curve; Inkscape: Path -> Simplify, Ctrl+L).",
                totalVertices));
        }
    }

    private static void CheckNearClosedGaps(
        ImportResult result,
        List<(Guid LayerId, Polyline2D Poly)> allPolys,
        double joinToleranceMm)
    {
        var openPolys = allPolys.Where(p => !p.Poly.IsClosed && p.Poly.Points.Count >= 2).ToList();
        if (openPolys.Count == 0) return;

        int nearClosedCount = 0;
        double smallestGapMm = double.MaxValue;

        foreach (var (_, poly) in openPolys)
        {
            double gap = poly.Points[0].DistanceTo(poly.Points[^1]);
            if (gap > joinToleranceMm && gap <= MaxNearClosedGapMm)
            {
                nearClosedCount++;
                if (gap < smallestGapMm) smallestGapMm = gap;
            }
        }

        if (openPolys.Count <= MaxOpenPolysForCrossGapScan)
        {
            for (int i = 0; i < openPolys.Count; i++)
            {
                var (layerA, polyA) = openPolys[i];
                var aStart = polyA.Points[0];
                var aEnd = polyA.Points[^1];

                for (int j = i + 1; j < openPolys.Count; j++)
                {
                    var (layerB, polyB) = openPolys[j];
                    if (layerA != layerB) continue;

                    var bStart = polyB.Points[0];
                    var bEnd = polyB.Points[^1];

                    double minGap = Math.Min(
                        Math.Min(aStart.DistanceTo(bStart), aStart.DistanceTo(bEnd)),
                        Math.Min(aEnd.DistanceTo(bStart), aEnd.DistanceTo(bEnd)));

                    if (minGap > joinToleranceMm && minGap <= MaxNearClosedGapMm)
                    {
                        nearClosedCount++;
                        if (minGap < smallestGapMm) smallestGapMm = minGap;
                    }
                }
            }
        }

        if (nearClosedCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "NEAR_CLOSED_GAPS",
                "Near-closed paths with small endpoint gaps",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} open path gap(s) between {1:0.###} mm and {2:0.#} mm were too wide to auto-join (smallest gap: {3:0.###} mm).",
                    nearClosedCount, joinToleranceMm, MaxNearClosedGapMm, smallestGapMm),
                "Fill engraving and kerf offset require closed contours. In Affinity Designer, select the open end nodes with the Node Tool (A) and click \"Close Curve\" or \"Join Curves\", or export SVG instead of fragmented DXF polylines.",
                nearClosedCount));
        }
    }

    private static void CheckOpenPathsOnFill(
        ImportResult result,
        LaserDocument document,
        List<(Guid LayerId, Polyline2D Poly)> allPolys)
    {
        int openOnFillCount = 0;
        foreach (var (layerId, poly) in allPolys)
        {
            if (poly.IsClosed) continue;
            var layer = document.GetLayer(layerId);
            if (layer != null && layer.Mode == LaserOperationMode.Fill)
            {
                openOnFillCount++;
            }
        }

        if (openOnFillCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "OPEN_PATHS_ON_FILL",
                "Open paths assigned to Fill layer",
                $"{openOnFillCount} open path(s) sit on a Fill layer and cannot be hatch-filled until closed.",
                "Hatch fill only processes closed loops. Close the contour in your vector editor (Affinity Designer: Node Tool -> Close Curve) or switch the layer mode to Line in BeamScribe.",
                openOnFillCount));
        }
    }

    private static (long, long, long, long) CanonicalSegmentKey(Point2D a, Point2D b)
    {
        long ax = (long)Math.Round(a.X * DuplicateQuantizeScale);
        long ay = (long)Math.Round(a.Y * DuplicateQuantizeScale);
        long bx = (long)Math.Round(b.X * DuplicateQuantizeScale);
        long by = (long)Math.Round(b.Y * DuplicateQuantizeScale);

        return (ax < bx || (ax == bx && ay <= by))
            ? (ax, ay, bx, by)
            : (bx, by, ax, ay);
    }
}
