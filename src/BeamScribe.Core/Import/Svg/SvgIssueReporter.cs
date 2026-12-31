using System.Globalization;
using BeamScribe.Core.Toolpath;

namespace BeamScribe.Core.Import;

internal static class SvgIssueReporter
{
    public static void EmitIssues(ImportResult result, SvgViewportInfo viewport, SvgValidationCounters counters)
    {
        if (viewport.UnitMode == SvgUnitMode.Percent)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "SVG_VIEWBOX_PERCENT_UNITS",
                "SVG uses percentage width/height (Affinity \"Set ViewBox\" mode)",
                "Percentage dimensions (e.g. width=\"100%\" height=\"100%\") carry no physical scale; BeamScribe assumed 96 DPI viewBox user units.",
                "In Affinity Designer -> Export -> SVG -> More, uncheck \"Set ViewBox\" and set Raster DPI = 96. Then verify exact dimensions in BeamScribe's Transform Bar."));
        }
        else if (viewport.UnitMode == SvgUnitMode.PixelOrUnitless)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "SVG_PX_UNITS_DPI",
                "SVG uses px or unitless dimensions (assumed 96 DPI)",
                "Files exported at 72 DPI (Affinity Designer / Adobe Illustrator defaults) import at 0.75x size when physical mm/in units are missing.",
                "Export with physical mm units, or set Raster DPI = 96 in Affinity Designer / Illustrator SVG export settings and verify imported size in the Transform Bar."));
        }

        if (counters.LiveTextCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "SVG_LIVE_TEXT",
                "Live SVG <text> elements converted with system fonts",
                $"{counters.LiveTextCount} live <text> element(s) rely on installed system fonts and may differ from your design.",
                "In Affinity Designer, select text -> Layer -> Convert to Curves (Ctrl+Enter) or enable \"Export text as curves\" in SVG Export -> More. In Inkscape: Path -> Object to Path. In Illustrator: Type -> Create Outlines.",
                counters.LiveTextCount));
        }

        if (counters.RasterImageCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "SVG_RASTER_IMAGE",
                "Embedded raster <image> elements ignored",
                $"{counters.RasterImageCount} embedded bitmap <image> element(s) were skipped because SVG vector import only reads paths.",
                "Trace bitmaps to vector curves before exporting (Inkscape: Path -> Trace Bitmap). In Affinity Designer, set SVG Export -> More -> Rasterize: Nothing.",
                counters.RasterImageCount));
        }

        if (counters.ClipMaskFilterCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "SVG_CLIP_MASK_FILTER",
                "SVG clipping paths, masks, or filters ignored",
                $"{counters.ClipMaskFilterCount} element(s) use clip-path, mask, or filter effects; unclipped underlying geometry was imported.",
                "Replace clipping masks with boolean geometry (Affinity Designer: Layer -> Geometry -> Intersect/Subtract; Inkscape: Path -> Intersection) and remove live FX/filters.",
                counters.ClipMaskFilterCount));
        }

        if (counters.HasCssStyleBlock && counters.HasClassAttribute)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "SVG_CSS_STYLE_BLOCK",
                "Internal CSS <style> rules detected",
                "This SVG pairs <style> blocks with class attributes; BeamScribe only reads inline style and presentation attributes, so layer colors may fall back to defaults.",
                "In Adobe Illustrator SVG Export, set CSS Properties = Presentation Attributes or Style Attributes. In Affinity Designer, avoid class-based CSS export."));
        }

        if (counters.InvalidPathCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Error,
                "SVG_INVALID_PATH",
                "Malformed SVG <path> data skipped",
                $"{counters.InvalidPathCount} <path> element(s) contained invalid path commands that could not be parsed.",
                "Re-save as Plain SVG in Inkscape or repair malformed path geometry in your vector editor.",
                counters.InvalidPathCount));
        }

        if (counters.BrokenUseCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "SVG_BROKEN_USE",
                "Unresolved SVG <use> symbol references",
                $"{counters.BrokenUseCount} <use> reference(s) pointed to missing or external IDs and could not be expanded.",
                "Detach symbols / unlink clones before exporting (Affinity Designer: Detach Symbol; Inkscape: Edit -> Clone -> Unlink Clone).",
                counters.BrokenUseCount));
        }

        if (counters.CyclicUseCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "SVG_CYCLIC_USE",
                "Cyclic SVG <use> symbol references skipped",
                $"{counters.CyclicUseCount} cyclic <use> reference(s) were skipped to prevent infinite recursion.",
                "Detach symbols / unlink clones before exporting (Affinity Designer: Detach Symbol; Inkscape: Edit -> Clone -> Unlink Clone).",
                counters.CyclicUseCount));
        }

        if (counters.ElementLimitExceeded)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "SVG_ELEMENT_LIMIT_EXCEEDED",
                "SVG element traversal limit reached",
                $"Import stopped after visiting {SvgImporter.MaxTraversedElements.ToString("N0", CultureInfo.InvariantCulture)} SVG elements; remaining geometry was skipped.",
                "Simplify or flatten deeply nested or repeated <use> symbols before importing, or split the design into smaller SVG files."));
        }

        if (counters.ForeignObjectCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "SVG_UNSUPPORTED_ELEMENT",
                "Unsupported <foreignObject> elements skipped",
                $"{counters.ForeignObjectCount} <foreignObject> element(s) were ignored.",
                "Convert HTML/embedded content to pure SVG vector curves before importing.",
                counters.ForeignObjectCount));
        }

        if (counters.TextLimitExceededCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "SVG_TEXT_LIMIT_EXCEEDED",
                "Oversized SVG <text> attributes clamped",
                $"{counters.TextLimitExceededCount} <text> element(s) exceeded the maximum font size ({ToolpathLimits.DefaultMaxFontSizeMm.ToString("N0", CultureInfo.InvariantCulture)}) or character length ({ToolpathLimits.DefaultMaxTextLength.ToString("N0", CultureInfo.InvariantCulture)}) and were bounded.",
                "Reduce text font size or split long text blocks before exporting to SVG.",
                counters.TextLimitExceededCount));
        }

        if (counters.VertexLimitExceededCount > 0)
        {
            result.AddIssue(new ImportIssue(
                ImportIssueSeverity.Warning,
                "SVG_VERTEX_LIMIT_EXCEEDED",
                "SVG curve flattening vertex budget exceeded",
                $"{counters.VertexLimitExceededCount} element(s) exceeded the maximum flattening budget of {ToolpathLimits.DefaultMaxFlattenedVertices.ToString("N0", CultureInfo.InvariantCulture)} vertices and were skipped.",
                "Simplify complex curves or reduce oversized path/text dimensions before importing.",
                counters.VertexLimitExceededCount));
        }
    }
}
