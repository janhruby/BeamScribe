using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;
using SkiaSharp;

namespace BeamScribe.Core.Import;

public sealed partial class SvgImporter
{
    public const long MaxSvgFileBytes = 50L * 1024 * 1024;
    public const int MaxTraversedElements = 50_000;
    private const double PxToMm = 25.4 / 96.0;
    private const string FileFormat = "SVG";
    private const string DefaultGroupName = "SVG Import";
    private const string ParseErrorCode = "SVG_PARSE_ERROR";
    private const string ParseErrorTitle = "Failed to parse SVG file";
    private const string ParseErrorRemediation = "Ensure the file is an uncompressed .svg XML document (not .svgz or a renamed bitmap). In Affinity Designer choose Export -> SVG (for export); in Inkscape save as Plain SVG.";

    public ImportResult ImportFile(string filePath, LaserDocument document, ImportOptions? options = null)
    {
        options ??= new ImportOptions();
        try
        {
            ImportPipelineHelpers.ValidateFileSize(filePath, MaxSvgFileBytes, FileFormat);

            string xml = File.ReadAllText(filePath);
            string name = Path.GetFileNameWithoutExtension(filePath);
            return ImportXml(xml, name, document, options);
        }
        catch (Exception ex)
        {
            return ImportPipelineHelpers.BuildParseErrorResult(
                Path.GetFileNameWithoutExtension(filePath),
                DefaultGroupName,
                FileFormat,
                ParseErrorCode,
                ParseErrorTitle,
                ParseErrorRemediation,
                ex,
                document);
        }
    }

    public ImportResult ImportXml(string svgXml, string groupName, LaserDocument document, ImportOptions? options = null)
    {
        options ??= new ImportOptions();
        XDocument xdoc;
        XElement? root;
        try
        {
            var xmlSettings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                MaxCharactersInDocument = MaxSvgFileBytes,
                MaxCharactersFromEntities = 1024
            };
            using var stringReader = new StringReader(svgXml);
            using var xmlReader = XmlReader.Create(stringReader, xmlSettings);
            xdoc = XDocument.Load(xmlReader, LoadOptions.None);
            root = xdoc.Root;
            if (root == null || !root.Name.LocalName.Equals("svg", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Document does not have an <svg> root element.");
            }
        }
        catch (Exception ex)
        {
            return ImportPipelineHelpers.BuildParseErrorResult(
                groupName,
                DefaultGroupName,
                FileFormat,
                ParseErrorCode,
                ParseErrorTitle,
                ParseErrorRemediation,
                ex,
                document);
        }

        var mapper = new ColorLayerMapper(document, options);
        var counters = new SvgValidationCounters();

        var defs = new Dictionary<string, XElement>(StringComparer.Ordinal);
        CollectDefs(root, defs, counters);

        var viewport = ParseViewport(root);

        // Build SVG-user-unit -> millimeter transform (still Y-down at this stage)
        Matrix2D rootMatrix;
        if (viewport.HasViewBox && viewport.VbW > 1e-6 && viewport.VbH > 1e-6)
        {
            double sx = viewport.WidthMm / viewport.VbW;
            double sy = viewport.HeightMm / viewport.VbH;
            double uniformScale = Math.Min(sx, sy);
            double offsetX = (viewport.WidthMm - viewport.VbW * uniformScale) * 0.5;
            double offsetY = (viewport.HeightMm - viewport.VbH * uniformScale) * 0.5;
            rootMatrix = new Matrix2D(
                uniformScale, 0,
                0, uniformScale,
                offsetX - viewport.VbX * uniformScale,
                offsetY - viewport.VbY * uniformScale);
        }
        else
        {
            rootMatrix = Matrix2D.CreateScale(PxToMm, PxToMm);
        }

        var defaultStyle = new SvgStyleState
        {
            Stroke = null,
            Fill = "#000000", // SVG default fill is black when unspecified
            IsVisible = true
        };

        var collected = new List<ShapeItem>();
        var activeUseIds = new HashSet<string>(StringComparer.Ordinal);
        TraverseElement(root, rootMatrix, defaultStyle, defs, mapper, options, counters, collected, activeUseIds, depth: 0);

        // Flip Y from SVG Y-down into Y-up mm coordinates cleanly.
        var yFlip = new Matrix2D(1, 0, 0, -1, 0, 0);
        foreach (var item in collected)
        {
            item.Transform = Matrix2D.Multiply(yFlip, item.Transform);
        }

        // Compute bounds and shift so bottom-left sits at options.PlaceAtOriginMm
        ImportPipelineHelpers.AlignShapesToOrigin(collected, options);

        var result = ImportPipelineHelpers.CreateImportResult(
            groupName,
            DefaultGroupName,
            document,
            collected,
            mapper.CreatedLayers);

        EmitSvgIssues(result, viewport, counters);
        ImportValidator.Validate(
            result,
            document,
            options,
            fileFormat: FileFormat,
            detectedUnits: viewport.DetectedUnitsLabel,
            autoJoinedCount: 0,
            degenerateEntityCount: counters.DegenerateCount);

        return result;
    }

    private static void EmitSvgIssues(ImportResult result, SvgViewportInfo viewport, SvgValidationCounters counters)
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
                $"Import stopped after visiting {MaxTraversedElements.ToString("N0", CultureInfo.InvariantCulture)} SVG elements; remaining geometry was skipped.",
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

    private static void CollectDefs(XElement root, Dictionary<string, XElement> defs, SvgValidationCounters counters)
    {
        foreach (var el in root.Descendants())
        {
            string local = el.Name.LocalName.ToLowerInvariant();
            if (local == "style" && !string.IsNullOrWhiteSpace(el.Value))
            {
                counters.HasCssStyleBlock = true;
            }
            if (el.Attribute("class") != null)
            {
                counters.HasClassAttribute = true;
            }

            var id = (string?)el.Attribute("id");
            if (!string.IsNullOrWhiteSpace(id) && !defs.ContainsKey(id))
            {
                defs[id] = el;
            }
        }
    }

    private static SvgViewportInfo ParseViewport(XElement root)
    {
        string? wAttr = (string?)root.Attribute("width");
        string? hAttr = (string?)root.Attribute("height");
        string? vbAttr = (string?)root.Attribute("viewBox");

        double vbX = 0, vbY = 0, vbW = 0, vbH = 0;
        bool hasVb = false;
        if (!string.IsNullOrWhiteSpace(vbAttr))
        {
            var nums = ParseNumberList(vbAttr);
            if (nums.Count >= 4)
            {
                vbX = nums[0];
                vbY = nums[1];
                vbW = nums[2];
                vbH = nums[3];
                hasVb = vbW > 0 && vbH > 0;
            }
        }

        var wKind = ClassifyLengthUnit(wAttr);
        var hKind = ClassifyLengthUnit(hAttr);

        SvgUnitMode mode;
        string unitsLabel;
        if (wKind.IsPhysical || hKind.IsPhysical)
        {
            mode = SvgUnitMode.Physical;
            string unitName = wKind.UnitName ?? hKind.UnitName ?? "mm";
            unitsLabel = hasVb ? $"{unitName} (viewBox)" : unitName;
        }
        else if (wKind.IsPercent || hKind.IsPercent)
        {
            mode = SvgUnitMode.Percent;
            unitsLabel = "Percentage / viewBox (assumed 96 DPI)";
        }
        else
        {
            mode = SvgUnitMode.PixelOrUnitless;
            unitsLabel = hasVb ? "px / unitless (viewBox, assumed 96 DPI)" : "px / unitless (assumed 96 DPI)";
        }

        double? wMm = ParseLengthToMm(wAttr, hasVb ? vbW * PxToMm : 100.0);
        double? hMm = ParseLengthToMm(hAttr, hasVb ? vbH * PxToMm : 100.0);

        double resolvedW = wMm ?? (hasVb ? vbW * PxToMm : 100.0);
        double resolvedH = hMm ?? (hasVb ? vbH * PxToMm : 100.0);
        return new SvgViewportInfo(vbX, vbY, vbW, vbH, resolvedW, resolvedH, hasVb, mode, unitsLabel);
    }

    private static (bool IsPhysical, bool IsPercent, string? UnitName) ClassifyLengthUnit(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (false, false, null);
        string s = raw.Trim().ToLowerInvariant();
        if (s.EndsWith('%')) return (false, true, "%");

        var match = LengthRegex().Match(s);
        if (!match.Success) return (false, false, null);
        string unit = match.Groups[2].Value;
        return unit switch
        {
            "mm" or "cm" or "in" or "pt" or "pc" => (true, false, unit),
            _ => (false, false, "px")
        };
    }

    private void TraverseElement(
        XElement el,
        Matrix2D parentMatrix,
        SvgStyleState parentStyle,
        Dictionary<string, XElement> defs,
        ColorLayerMapper mapper,
        ImportOptions options,
        SvgValidationCounters counters,
        List<ShapeItem> output,
        HashSet<string> activeUseIds,
        int depth)
    {
        if (counters.ElementLimitExceeded) return;
        if (++counters.TraversedElementCount > MaxTraversedElements)
        {
            counters.ElementLimitExceeded = true;
            return;
        }

        if (depth > 32) return;

        string localName = el.Name.LocalName.ToLowerInvariant();
        if (localName is "defs" or "style" or "metadata" or "title" or "desc" or "clippath" or "mask" or "pattern" or "lineargradient" or "radialgradient")
        {
            return;
        }

        var style = MergeStyle(parentStyle, el, out bool usesClipMaskOrFilter);
        if (!style.IsVisible) return;

        if (usesClipMaskOrFilter)
        {
            counters.ClipMaskFilterCount++;
        }

        if (localName == "image")
        {
            counters.RasterImageCount++;
            return;
        }

        if (localName == "foreignobject")
        {
            counters.ForeignObjectCount++;
            return;
        }

        var localTransform = ParseTransform((string?)el.Attribute("transform"));
        var worldMatrix = Matrix2D.Multiply(parentMatrix, localTransform);

        if (localName is "svg" or "g" or "a" or "symbol")
        {
            string? elementId = (string?)el.Attribute("id");
            bool addedElementId = !string.IsNullOrWhiteSpace(elementId) && activeUseIds.Add(elementId);
            try
            {
                foreach (var child in el.Elements())
                {
                    if (counters.ElementLimitExceeded) break;
                    TraverseElement(child, worldMatrix, style, defs, mapper, options, counters, output, activeUseIds, depth + 1);
                }
            }
            finally
            {
                if (addedElementId)
                {
                    activeUseIds.Remove(elementId!);
                }
            }
            return;
        }

        if (localName == "use")
        {
            string? href = (string?)el.Attribute("href")
                           ?? (string?)el.Attribute(XName.Get("href", "http://www.w3.org/1999/xlink"));
            if (!string.IsNullOrWhiteSpace(href) && href.StartsWith('#'))
            {
                string targetId = href[1..];
                if (defs.TryGetValue(targetId, out var target))
                {
                    string? useId = (string?)el.Attribute("id");
                    bool addedUseId = !string.IsNullOrWhiteSpace(useId) && activeUseIds.Add(useId);
                    try
                    {
                        if (!activeUseIds.Add(targetId))
                        {
                            counters.CyclicUseCount++;
                            return;
                        }

                        try
                        {
                            double ux = ParseLengthInUserUnits((string?)el.Attribute("x")) ?? 0;
                            double uy = ParseLengthInUserUnits((string?)el.Attribute("y")) ?? 0;
                            var useMatrix = Matrix2D.Multiply(worldMatrix, Matrix2D.CreateTranslation(ux, uy));
                            TraverseElement(target, useMatrix, style, defs, mapper, options, counters, output, activeUseIds, depth + 1);
                        }
                        finally
                        {
                            activeUseIds.Remove(targetId);
                        }
                    }
                    finally
                    {
                        if (addedUseId)
                        {
                            activeUseIds.Remove(useId!);
                        }
                    }
                    return;
                }
            }

            counters.BrokenUseCount++;
            return;
        }

        if (localName == "text")
        {
            counters.LiveTextCount++;
        }

        // Convert geometry element into SKPath in local SVG user units
        using var skPath = BuildPathForElement(el, localName, counters);
        if (skPath == null || skPath.IsEmpty) return;

        List<Polyline2D> polylines;
        try
        {
            polylines = PathFlattener.FlattenSKPath(skPath, Math.Max(0.005, options.CurveToleranceMm));
        }
        catch (ToolpathLimitExceededException)
        {
            counters.VertexLimitExceededCount++;
            return;
        }
        if (polylines.Count == 0) return;

        bool hasStroke = !string.IsNullOrWhiteSpace(style.Stroke) &&
                         !style.Stroke.Equals("none", StringComparison.OrdinalIgnoreCase);
        bool hasFill = !string.IsNullOrWhiteSpace(style.Fill) &&
                       !style.Fill.Equals("none", StringComparison.OrdinalIgnoreCase);
        bool preferFill = hasFill && !hasStroke;

        Guid layerId = mapper.ResolveLayerForSvg(style.Stroke, style.Fill, preferFill);

        // Transform flattened points into mm (still SVG Y-down; outer caller flips Y)
        var mmPolys = polylines.Select(p => p.Transform(worldMatrix)).ToList();

        var shape = new PathShape
        {
            Name = (string?)el.Attribute("id") ?? localName,
            LayerId = layerId,
            Transform = Matrix2D.Identity,
            SubPaths = mmPolys
        };
        output.Add(shape);
    }

    private static SKPath? BuildPathForElement(XElement el, string localName, SvgValidationCounters counters)
    {
        switch (localName)
        {
            case "path":
                {
                    string? d = (string?)el.Attribute("d");
                    if (string.IsNullOrWhiteSpace(d)) return null;
                    var p = SKPath.ParseSvgPathData(d);
                    if (p == null)
                    {
                        counters.InvalidPathCount++;
                    }
                    return p;
                }

            case "rect":
                {
                    double x = ParseLengthInUserUnits((string?)el.Attribute("x")) ?? 0;
                    double y = ParseLengthInUserUnits((string?)el.Attribute("y")) ?? 0;
                    double w = ParseLengthInUserUnits((string?)el.Attribute("width")) ?? 0;
                    double h = ParseLengthInUserUnits((string?)el.Attribute("height")) ?? 0;
                    if (w <= 0 || h <= 0)
                    {
                        counters.DegenerateCount++;
                        return null;
                    }

                    double? rxAttr = ParseLengthInUserUnits((string?)el.Attribute("rx"));
                    double? ryAttr = ParseLengthInUserUnits((string?)el.Attribute("ry"));
                    double rx = rxAttr ?? ryAttr ?? 0;
                    double ry = ryAttr ?? rxAttr ?? 0;
                    rx = Math.Clamp(rx, 0, w * 0.5);
                    ry = Math.Clamp(ry, 0, h * 0.5);

                    var builder = new SKPathBuilder();
                    if (rx > 0 || ry > 0)
                        builder.AddRoundRect(new SKRect((float)x, (float)y, (float)(x + w), (float)(y + h)), (float)rx, (float)ry);
                    else
                        builder.AddRect(new SKRect((float)x, (float)y, (float)(x + w), (float)(y + h)));
                    return builder.Detach();
                }

            case "circle":
                {
                    double cx = ParseLengthInUserUnits((string?)el.Attribute("cx")) ?? 0;
                    double cy = ParseLengthInUserUnits((string?)el.Attribute("cy")) ?? 0;
                    double r = ParseLengthInUserUnits((string?)el.Attribute("r")) ?? 0;
                    if (r <= 0)
                    {
                        counters.DegenerateCount++;
                        return null;
                    }
                    var builder = new SKPathBuilder();
                    builder.AddCircle((float)cx, (float)cy, (float)r);
                    return builder.Detach();
                }

            case "ellipse":
                {
                    double cx = ParseLengthInUserUnits((string?)el.Attribute("cx")) ?? 0;
                    double cy = ParseLengthInUserUnits((string?)el.Attribute("cy")) ?? 0;
                    double rx = ParseLengthInUserUnits((string?)el.Attribute("rx")) ?? 0;
                    double ry = ParseLengthInUserUnits((string?)el.Attribute("ry")) ?? 0;
                    if (rx <= 0 || ry <= 0)
                    {
                        counters.DegenerateCount++;
                        return null;
                    }
                    var builder = new SKPathBuilder();
                    builder.AddOval(new SKRect((float)(cx - rx), (float)(cy - ry), (float)(cx + rx), (float)(cy + ry)));
                    return builder.Detach();
                }

            case "line":
                {
                    double x1 = ParseLengthInUserUnits((string?)el.Attribute("x1")) ?? 0;
                    double y1 = ParseLengthInUserUnits((string?)el.Attribute("y1")) ?? 0;
                    double x2 = ParseLengthInUserUnits((string?)el.Attribute("x2")) ?? 0;
                    double y2 = ParseLengthInUserUnits((string?)el.Attribute("y2")) ?? 0;
                    if (Math.Abs(x2 - x1) < 1e-6 && Math.Abs(y2 - y1) < 1e-6)
                    {
                        counters.DegenerateCount++;
                        return null;
                    }
                    var builder = new SKPathBuilder();
                    builder.MoveTo((float)x1, (float)y1);
                    builder.LineTo((float)x2, (float)y2);
                    return builder.Detach();
                }

            case "polyline":
            case "polygon":
                {
                    var nums = ParseNumberList((string?)el.Attribute("points"));
                    if (nums.Count < 4)
                    {
                        counters.DegenerateCount++;
                        return null;
                    }
                    var builder = new SKPathBuilder();
                    builder.MoveTo((float)nums[0], (float)nums[1]);
                    for (int i = 2; i + 1 < nums.Count; i += 2)
                    {
                        builder.LineTo((float)nums[i], (float)nums[i + 1]);
                    }
                    if (localName == "polygon") builder.Close();
                    return builder.Detach();
                }

            case "text":
                {
                    string text = ExtractBoundedSvgText(el, ToolpathLimits.DefaultMaxTextLength, out bool textTruncated);
                    if (string.IsNullOrEmpty(text)) return null;

                    double x = ParseLengthInUserUnits((string?)el.Attribute("x")) ?? 0;
                    double y = ParseLengthInUserUnits((string?)el.Attribute("y")) ?? 0;
                    if (!double.IsFinite(x)) x = 0;
                    if (!double.IsFinite(y)) y = 0;

                    string fontFamily = (string?)el.Attribute("font-family") ?? "Arial";
                    double fontSize = ParseLengthInUserUnits((string?)el.Attribute("font-size")) ?? 16.0;
                    bool fontSizeOutOfBounds = !double.IsFinite(fontSize) || fontSize > ToolpathLimits.DefaultMaxFontSizeMm;
                    if (textTruncated || fontSizeOutOfBounds)
                    {
                        counters.TextLimitExceededCount++;
                    }
                    double boundedFontSize = ToolpathLimits.ClampFontSizeMm(fontSize, fallback: 16.0);

                    using var typeface = SKTypeface.FromFamilyName(fontFamily.Split(',')[0].Trim().Trim('\'', '"'))
                                         ?? SKTypeface.Default;
                    using var font = new SKFont(typeface, (float)boundedFontSize);
                    return font.GetTextPath(text, new SKPoint((float)x, (float)y));
                }

            default:
                return null;
        }
    }

    private static string ExtractBoundedSvgText(XElement el, int maxLength, out bool truncated)
    {
        var sb = new StringBuilder();
        bool started = false;
        bool wasTruncated = false;

        void AppendSegment(string segment)
        {
            if (string.IsNullOrEmpty(segment) || wasTruncated) return;
            foreach (char ch in segment)
            {
                if (!started)
                {
                    if (char.IsWhiteSpace(ch)) continue;
                    started = true;
                }

                if (sb.Length < maxLength)
                {
                    sb.Append(ch);
                }
                else if (!char.IsWhiteSpace(ch))
                {
                    wasTruncated = true;
                    return;
                }
            }
        }

        foreach (var textNode in el.Nodes().OfType<XText>())
        {
            AppendSegment(textNode.Value);
            if (wasTruncated) break;
        }

        if (!wasTruncated)
        {
            foreach (var tspan in el.Elements().Where(c => c.Name.LocalName == "tspan"))
            {
                AppendSegment(tspan.Value);
                if (wasTruncated) break;
            }
        }

        truncated = wasTruncated;
        return sb.ToString().TrimEnd();
    }

    private enum SvgUnitMode
    {
        Physical,
        Percent,
        PixelOrUnitless
    }

    private sealed record SvgViewportInfo(
        double VbX,
        double VbY,
        double VbW,
        double VbH,
        double WidthMm,
        double HeightMm,
        bool HasViewBox,
        SvgUnitMode UnitMode,
        string DetectedUnitsLabel);

    private sealed class SvgValidationCounters
    {
        public int LiveTextCount { get; set; }
        public int RasterImageCount { get; set; }
        public int ClipMaskFilterCount { get; set; }
        public int InvalidPathCount { get; set; }
        public int BrokenUseCount { get; set; }
        public int CyclicUseCount { get; set; }
        public int ForeignObjectCount { get; set; }
        public int TextLimitExceededCount { get; set; }
        public int VertexLimitExceededCount { get; set; }
        public int DegenerateCount { get; set; }
        public int TraversedElementCount { get; set; }
        public bool ElementLimitExceeded { get; set; }
        public bool HasCssStyleBlock { get; set; }
        public bool HasClassAttribute { get; set; }
    }

    private sealed class SvgStyleState
    {
        public string? Stroke { get; init; }
        public string? Fill { get; init; }
        public bool IsVisible { get; init; } = true;
    }

    private static readonly string[] StylePresentationAttributes =
    [
        "display",
        "visibility",
        "stroke",
        "fill",
        "clip-path",
        "mask",
        "filter"
    ];

    private static SvgStyleState MergeStyle(SvgStyleState parent, XElement el, out bool usesClipMaskOrFilter)
    {
        string? stroke = parent.Stroke;
        string? fill = parent.Fill;
        bool visible = parent.IsVisible;
        bool clipMaskFilter = false;

        void ApplyStyleProperty(string prop, string val)
        {
            switch (prop)
            {
                case "display":
                    if (val.Equals("none", StringComparison.OrdinalIgnoreCase)) visible = false;
                    break;
                case "visibility":
                    if (val.Equals("hidden", StringComparison.OrdinalIgnoreCase) || val.Equals("collapse", StringComparison.OrdinalIgnoreCase))
                        visible = false;
                    break;
                case "stroke":
                    stroke = val;
                    break;
                case "fill":
                    fill = val;
                    break;
                case "clip-path" or "mask" or "filter":
                    if (!val.Equals("none", StringComparison.OrdinalIgnoreCase)) clipMaskFilter = true;
                    break;
            }
        }

        foreach (string prop in StylePresentationAttributes)
        {
            var val = (string?)el.Attribute(prop);
            if (!string.IsNullOrWhiteSpace(val))
            {
                ApplyStyleProperty(prop, val.Trim());
            }
        }

        string? styleAttr = (string?)el.Attribute("style");
        if (!string.IsNullOrWhiteSpace(styleAttr))
        {
            foreach (var decl in styleAttr.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int idx = decl.IndexOf(':');
                if (idx <= 0) continue;
                string prop = decl[..idx].Trim().ToLowerInvariant();
                string val = decl[(idx + 1)..].Trim();
                ApplyStyleProperty(prop, val);
            }
        }

        usesClipMaskOrFilter = clipMaskFilter;
        return new SvgStyleState { Stroke = stroke, Fill = fill, IsVisible = visible };
    }

    private static double? ParseLengthToMm(string? raw, double percentBaseMm = 100.0)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string s = raw.Trim().ToLowerInvariant();
        if (s.EndsWith('%'))
        {
            if (double.TryParse(s[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double pct))
                return percentBaseMm * pct / 100.0;
            return null;
        }

        var match = LengthRegex().Match(s);
        if (!match.Success) return null;
        if (!double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double val))
            return null;

        return match.Groups[2].Value switch
        {
            "" or "px" => val * PxToMm,
            "mm" => val,
            "cm" => val * 10.0,
            "in" => val * 25.4,
            "pt" => val * (25.4 / 72.0),
            "pc" => val * (25.4 / 6.0),
            _ => val * PxToMm
        };
    }

    private static double? ParseLengthInUserUnits(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.TrimEnd().EndsWith('%'))
            return null;

        return ParseLengthToMm(raw) / PxToMm;
    }

    private static Matrix2D ParseTransform(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Matrix2D.Identity;

        var result = Matrix2D.Identity;
        foreach (Match m in TransformRegex().Matches(raw))
        {
            string fn = m.Groups[1].Value.ToLowerInvariant();
            var args = ParseNumberList(m.Groups[2].Value);
            Matrix2D step = Matrix2D.Identity;

            switch (fn)
            {
                case "matrix" when args.Count >= 6:
                    step = new Matrix2D(args[0], args[2], args[1], args[3], args[4], args[5]);
                    break;
                case "translate" when args.Count >= 1:
                    step = Matrix2D.CreateTranslation(args[0], args.Count >= 2 ? args[1] : 0);
                    break;
                case "scale" when args.Count >= 1:
                    step = Matrix2D.CreateScale(args[0], args.Count >= 2 ? args[1] : args[0]);
                    break;
                case "rotate" when args.Count >= 1:
                    step = args.Count >= 3
                        ? Matrix2D.CreateRotationDegrees(args[0], args[1], args[2])
                        : Matrix2D.CreateRotationDegrees(args[0]);
                    break;
                case "skewx" when args.Count >= 1:
                    step = Matrix2D.CreateSkewXDegrees(args[0]);
                    break;
                case "skewy" when args.Count >= 1:
                    step = Matrix2D.CreateSkewYDegrees(args[0]);
                    break;
            }

            result = Matrix2D.Multiply(result, step);
        }

        return result;
    }

    private static List<double> ParseNumberList(string? raw)
    {
        var list = new List<double>();
        if (string.IsNullOrWhiteSpace(raw)) return list;
        foreach (Match m in NumberRegex().Matches(raw))
        {
            if (double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            {
                list.Add(v);
            }
        }
        return list;
    }

    [GeneratedRegex(@"^([+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?)\s*(mm|cm|in|pt|pc|px)?$", RegexOptions.None, 2000)]
    private static partial Regex LengthRegex();

    [GeneratedRegex(@"([a-zA-Z]+)\s*\(([^)]*)\)", RegexOptions.None, 2000)]
    private static partial Regex TransformRegex();

    [GeneratedRegex(@"[+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?", RegexOptions.None, 2000)]
    private static partial Regex NumberRegex();
}
