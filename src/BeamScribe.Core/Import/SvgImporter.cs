using System.Xml;
using System.Xml.Linq;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;

namespace BeamScribe.Core.Import;

public sealed class SvgImporter : ISvgImporter
{
    public const long MaxSvgFileBytes = 50L * 1024 * 1024;
    public const int MaxTraversedElements = 50_000;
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
        XElement root;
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
            var xdoc = XDocument.Load(xmlReader, LoadOptions.None);
            root = xdoc.Root ?? throw new InvalidDataException("Document does not have an <svg> root element.");
            if (!root.Name.LocalName.Equals("svg", StringComparison.OrdinalIgnoreCase))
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

        var viewport = SvgTransformAndLengthParser.ParseViewport(root);
        var rootMatrix = BuildRootMatrix(viewport);

        var defaultStyle = new SvgStyleState
        {
            Stroke = null,
            Fill = "#000000", // SVG default fill is black when unspecified
            IsVisible = true
        };

        var collected = new List<ShapeItem>();
        var activeUseIds = new HashSet<string>(StringComparer.Ordinal);
        TraverseElement(root, rootMatrix, defaultStyle, defs, mapper, options, counters, collected, activeUseIds, depth: 0);

        ImportPipelineHelpers.AlignShapesToOrigin(collected, options);

        var result = ImportPipelineHelpers.CreateImportResult(
            groupName,
            DefaultGroupName,
            document,
            collected,
            mapper.CreatedLayers);

        SvgIssueReporter.EmitIssues(result, viewport, counters);
        ImportValidator.Validate(
            result,
            document,
            options,
            fileFormat: FileFormat,
            detectedUnits: viewport.DetectedUnitsLabel,
            degenerateEntityCount: counters.DegenerateCount);

        return result;
    }

    private static Matrix2D BuildRootMatrix(SvgViewportInfo viewport)
    {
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
            rootMatrix = Matrix2D.CreateScale(SvgTransformAndLengthParser.PxToMm, SvgTransformAndLengthParser.PxToMm);
        }

        return Matrix2D.Multiply(new Matrix2D(1, 0, 0, -1, 0, 0), rootMatrix);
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

        var style = SvgStyleResolver.MergeStyle(parentStyle, el, out bool usesClipMaskOrFilter);
        if (!style.IsVisible) return;

        if (usesClipMaskOrFilter) counters.ClipMaskFilterCount++;
        if (localName == "image") { counters.RasterImageCount++; return; }
        if (localName == "foreignobject") { counters.ForeignObjectCount++; return; }

        var localTransform = SvgTransformAndLengthParser.ParseTransform((string?)el.Attribute("transform"));
        var worldMatrix = Matrix2D.Multiply(parentMatrix, localTransform);

        if (localName is "svg" or "g" or "a" or "symbol")
        {
            TraverseContainer(el, worldMatrix, style, defs, mapper, options, counters, output, activeUseIds, depth);
            return;
        }

        if (localName == "use")
        {
            TraverseUse(el, worldMatrix, style, defs, mapper, options, counters, output, activeUseIds, depth);
            return;
        }

        if (localName == "text") counters.LiveTextCount++;

        using var skPath = SvgElementPathBuilder.BuildPathForElement(el, localName, counters);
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
        Guid layerId = mapper.ResolveLayerForSvg(style.Stroke, style.Fill, hasFill && !hasStroke);

        output.Add(new PathShape
        {
            Name = (string?)el.Attribute("id") ?? localName,
            LayerId = layerId,
            Transform = Matrix2D.Identity,
            SubPaths = [.. polylines.Select(p => p.Transform(worldMatrix))]
        });
    }

    private void TraverseContainer(
        XElement el,
        Matrix2D worldMatrix,
        SvgStyleState style,
        Dictionary<string, XElement> defs,
        ColorLayerMapper mapper,
        ImportOptions options,
        SvgValidationCounters counters,
        List<ShapeItem> output,
        HashSet<string> activeUseIds,
        int depth)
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
            if (addedElementId) activeUseIds.Remove(elementId!);
        }
    }

    private void TraverseUse(
        XElement el,
        Matrix2D worldMatrix,
        SvgStyleState style,
        Dictionary<string, XElement> defs,
        ColorLayerMapper mapper,
        ImportOptions options,
        SvgValidationCounters counters,
        List<ShapeItem> output,
        HashSet<string> activeUseIds,
        int depth)
    {
        string? href = (string?)el.Attribute("href")
                       ?? (string?)el.Attribute(XName.Get("href", "http://www.w3.org/1999/xlink"));
        if (!string.IsNullOrWhiteSpace(href) && href.StartsWith('#') && defs.TryGetValue(href[1..], out var target))
        {
            string targetId = href[1..];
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
                    double ux = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("x")) ?? 0;
                    double uy = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("y")) ?? 0;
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
                if (addedUseId) activeUseIds.Remove(useId!);
            }
            return;
        }

        counters.BrokenUseCount++;
    }
}
