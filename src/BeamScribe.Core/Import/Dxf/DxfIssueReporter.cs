using System.Globalization;
using IxMilia.Dxf;

namespace BeamScribe.Core.Import;

internal static class DxfIssueReporter
{
    public static void EmitIssues(
        ImportResult result,
        DxfUnits rawUnits,
        DxfLengthUnit unitlessDefault,
        DxfValidationCounters counters)
    {
        if (rawUnits == DxfUnits.Unitless)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "DXF_UNITLESS",
                "DXF has no physical units ($INSUNITS is Unitless)",
                $"Assumed {unitlessDefault}. Affinity Designer and several 2D editors omit $INSUNITS in DXF exports, which can cause a 25.4x (inch/mm) scale mismatch.",
                "Design 1:1 in millimeters, verify imported width/height against a known reference shape (e.g. a 100 mm test square), or export SVG at 96 DPI instead of DXF from Affinity Designer."));
        }

        if (counters.TextCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "DXF_TEXT_SKIPPED",
                "Live DXF text objects skipped",
                $"{counters.TextCount} live TEXT/MTEXT entity/entities cannot be converted without CAD SHX/TrueType font metrics.",
                "In Affinity Designer, select all text -> Layer -> Convert to Curves (Ctrl+Enter), then Geometry -> Add if script letters overlap. In Inkscape: Path -> Object to Path. In Illustrator: Type -> Create Outlines.",
                counters.TextCount));
        }

        if (counters.HatchCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "DXF_HATCH_SKIPPED",
                "CAD HATCH fill patterns skipped",
                $"{counters.HatchCount} DXF HATCH entity/entities were ignored.",
                "Delete CAD hatch entities and keep only closed boundary outlines, then set the layer mode to Fill in BeamScribe.",
                counters.HatchCount));
        }

        if (counters.ImageCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "DXF_IMAGE_SKIPPED",
                "Embedded images or underlays skipped",
                $"{counters.ImageCount} raster IMAGE/UNDERLAY/WIPEOUT entity/entities were ignored.",
                "Trace bitmaps into vector curves before exporting (e.g. Inkscape: Path -> Trace Bitmap).",
                counters.ImageCount));
        }

        if (counters.AnnotationCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "DXF_ANNOTATION_SKIPPED",
                "CAD dimensions and annotations skipped",
                $"{counters.AnnotationCount} DIMENSION/LEADER/ATTRIB annotation entity/entities were skipped.",
                "Hide or delete dimension and callout layers before exporting for laser cutting.",
                counters.AnnotationCount));
        }

        if (counters.OtherUnsupportedCounts.Count > 0)
        {
            int total = counters.OtherUnsupportedCounts.Values.Sum();
            string summaryList = string.Join(", ", counters.OtherUnsupportedCounts
                .OrderByDescending(kv => kv.Value)
                .Select(kv => $"{kv.Key} ({kv.Value})"));

            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "DXF_UNSUPPORTED_ENTITY",
                "Unsupported DXF entity types skipped",
                $"Skipped {total} unsupported entity/entities: {summaryList}.",
                "Export a flat 2D sketch/projection (Fusion 360: right-click Sketch -> Save As DXF; AutoCAD: FLATTEN / EXPLODE).",
                total));
        }

        if (counters.MissingBlockCounts.Count > 0)
        {
            int total = counters.MissingBlockCounts.Values.Sum();
            string names = string.Join(", ", counters.MissingBlockCounts
                .OrderByDescending(kv => kv.Value)
                .Select(kv => $"'{kv.Key}' ({kv.Value})"));

            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "DXF_MISSING_BLOCK",
                "Missing DXF block definitions",
                $"Could not expand {total} INSERT reference(s) for missing block(s): {names}.",
                "Explode or purge broken block references (EXPLODE / PURGE) in your CAD tool before exporting.",
                total));
        }

        if (counters.BlockDepthExceededCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "DXF_BLOCK_DEPTH",
                "Nested DXF block recursion limit reached",
                $"{counters.BlockDepthExceededCount} nested INSERT reference(s) exceeded depth 16 and were skipped.",
                "Explode deeply nested or circular blocks before exporting DXF.",
                counters.BlockDepthExceededCount));
        }

        if (counters.CyclicBlockCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "DXF_BLOCK_CYCLE",
                "Circular DXF block references skipped",
                $"{counters.CyclicBlockCount} cyclic INSERT reference(s) were skipped to prevent infinite block expansion.",
                "Explode or remove circular block references in your CAD tool before exporting DXF.",
                counters.CyclicBlockCount));
        }

        if (counters.EntityLimitReached)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "DXF_ENTITY_LIMIT",
                "DXF entity expansion limit reached",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Stopped expanding DXF entities after reaching the maximum limit of {0:N0} entities; remaining geometry was omitted.",
                    DxfImporter.MaxExpandedEntities),
                "Simplify or split the DXF drawing into smaller files, or reduce deeply nested repeated block instances before exporting."));
        }

        if (counters.VertexLimitReached)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "DXF_VERTEX_LIMIT",
                "DXF vertex expansion limit reached",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Stopped expanding DXF geometry after reaching the maximum limit of {0:N0} vertices; remaining geometry was omitted.",
                    DxfImporter.MaxTotalVertices),
                "Simplify curves or polylines, increase curve tolerance, or split the DXF drawing into smaller files before exporting."));
        }

        if (counters.SplineFallbackCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "DXF_SPLINE_FALLBACK",
                "Splines approximated using fallback knots or fit points",
                $"{counters.SplineFallbackCount} SPLINE entity/entities had non-standard knot vectors or missing control points and used fallback approximation.",
                "Export SVG from Affinity Designer to preserve smooth Bezier curves, or convert splines to arcs/polylines in your CAD application before exporting DXF.",
                counters.SplineFallbackCount));
        }

        if (counters.HasZVariation)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "DXF_3D_FLATTENED",
                "3D Z-coordinates flattened onto 2D XY plane",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Geometry spans {0:0.##} mm in Z (from {1:0.##} to {2:0.##} mm); Z elevation was discarded.",
                    counters.ZSpanMm, counters.MinZMm, counters.MaxZMm),
                "Export a flat 2D top projection or sketch instead of a 3D model so tilted edges do not foreshorten."));
        }
    }
}
