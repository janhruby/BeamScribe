using System.Globalization;
using IxMilia.Dxf;
using IxMilia.Dxf.Blocks;
using IxMilia.Dxf.Entities;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Import;

public sealed class DxfImporter
{
    public const long MaxDxfFileBytes = 100L * 1024 * 1024;
    public const int MaxExpandedEntities = 100_000;
    public const int MaxTotalVertices = 1_000_000;
    private const string FileFormat = "DXF";
    private const string DefaultGroupName = "DXF Import";
    private const string ParseErrorCode = "DXF_PARSE_ERROR";
    private const string ParseErrorTitle = "Failed to parse DXF file";
    private const string ParseErrorRemediation = "Re-export as AutoCAD 2000-2018 ASCII DXF or DXF R12 (avoid binary DXF). From Affinity Designer, prefer exporting SVG (96 DPI) when DXF fails to parse.";

    public ImportResult ImportFile(string filePath, LaserDocument document, ImportOptions? options = null)
    {
        options ??= new ImportOptions();
        try
        {
            ImportPipelineHelpers.ValidateFileSize(filePath, MaxDxfFileBytes, FileFormat);

            var dxf = DxfFile.Load(filePath);
            string name = Path.GetFileNameWithoutExtension(filePath);
            return ImportDxf(dxf, name, document, options);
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

    public ImportResult ImportStream(Stream stream, string groupName, LaserDocument document, ImportOptions? options = null)
        => ImportStream(stream, groupName, document, options, MaxDxfFileBytes);

    internal ImportResult ImportStream(
        Stream stream,
        string groupName,
        LaserDocument document,
        ImportOptions? options,
        long maxFileBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxFileBytes);
        options ??= new ImportOptions();
        try
        {
            if (stream.CanSeek && (stream.Length - stream.Position) > maxFileBytes)
            {
                throw new InvalidDataException(FormatMaxSizeExceededMessage(maxFileBytes));
            }

            DxfFile dxf;
            if (stream.CanSeek)
            {
                dxf = DxfFile.Load(stream);
            }
            else
            {
                using var bounded = new BoundedReadStream(stream, maxFileBytes);
                dxf = DxfFile.Load(bounded);
            }

            return ImportDxf(dxf, groupName, document, options);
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
    }

    private static string FormatMaxSizeExceededMessage(long maxBytes)
        => maxBytes >= 1024 * 1024
            ? string.Create(CultureInfo.InvariantCulture, $"DXF file exceeds maximum supported size of {maxBytes / (1024 * 1024)} MB.")
            : string.Create(CultureInfo.InvariantCulture, $"DXF file exceeds maximum supported size of {maxBytes} bytes.");

    public ImportResult ImportDxf(DxfFile dxf, string groupName, LaserDocument document, ImportOptions? options = null)
    {
        options ??= new ImportOptions();
        var mapper = new ColorLayerMapper(document, options);
        var counters = new DxfValidationCounters();

        var rawUnits = dxf.Header.DefaultDrawingUnits;
        double unitScaleMm = ResolveUnitScaleMm(rawUnits, options.DefaultUnitlessDxfUnit);
        string detectedUnits = DescribeDxfUnits(rawUnits, options.DefaultUnitlessDxfUnit);

        var blocks = dxf.Blocks
            .Where(b => !string.IsNullOrWhiteSpace(b.Name))
            .GroupBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var layerColors = dxf.Layers
            .Where(l => !string.IsNullOrWhiteSpace(l.Name))
            .GroupBy(l => l.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => ColorLayerMapper.AciColorToHex(g.First().Color.RawValue),
                StringComparer.OrdinalIgnoreCase);

        var perLayerPolylines = new Dictionary<Guid, List<Polyline2D>>();
        var scaleMatrix = Matrix2D.CreateScale(unitScaleMm, unitScaleMm);
        var activeBlocks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entity in dxf.Entities)
        {
            if (counters.EntityLimitReached || counters.VertexLimitReached)
            {
                break;
            }

            ExtractEntity(entity, scaleMatrix, unitScaleMm, "0", blocks, layerColors, mapper, options, counters, perLayerPolylines, activeBlocks, depth: 0);
        }

        var children = new List<ShapeItem>();
        foreach (var (layerId, rawPolys) in perLayerPolylines)
        {
            var polys = options.AutoJoinOpenPaths
                ? PathFlattener.AutoJoinOpenPolylines(rawPolys, options.JoinToleranceMm)
                : rawPolys;

            if (polys.Count == 0) continue;

            children.Add(new PathShape
            {
                Name = document.GetLayer(layerId)?.Name ?? "DXF Path",
                LayerId = layerId,
                Transform = Matrix2D.Identity,
                SubPaths = polys
            });
        }

        ImportPipelineHelpers.AlignShapesToOrigin(children, options);

        var result = ImportPipelineHelpers.CreateImportResult(
            groupName,
            DefaultGroupName,
            document,
            children,
            mapper.CreatedLayers);

        EmitDxfIssues(result, rawUnits, options.DefaultUnitlessDxfUnit, counters);
        ImportValidator.Validate(
            result,
            document,
            options,
            fileFormat: FileFormat,
            detectedUnits: detectedUnits,
            degenerateEntityCount: counters.DegenerateCount);

        return result;
    }

    private static void EmitDxfIssues(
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
                    MaxExpandedEntities),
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
                    MaxTotalVertices),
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

    private void ExtractEntity(
        DxfEntity entity,
        Matrix2D transform,
        double unitScaleMm,
        string inheritedLayer,
        Dictionary<string, DxfBlock> blocks,
        Dictionary<string, string> layerColors,
        ColorLayerMapper mapper,
        ImportOptions options,
        DxfValidationCounters counters,
        Dictionary<Guid, List<Polyline2D>> perLayerPolylines,
        HashSet<string> activeBlocks,
        int depth)
    {
        if (counters.VertexLimitReached)
        {
            return;
        }

        if (counters.ExpandedEntityCount >= MaxExpandedEntities)
        {
            counters.EntityLimitReached = true;
            return;
        }

        counters.ExpandedEntityCount++;

        if (depth > 16)
        {
            counters.BlockDepthExceededCount++;
            return;
        }

        string layerName = string.IsNullOrWhiteSpace(entity.Layer) || entity.Layer == "0"
            ? inheritedLayer
            : entity.Layer;

        if (entity is DxfInsert insert)
        {
            string blockName = insert.Name ?? string.Empty;
            if (string.IsNullOrWhiteSpace(blockName) || !blocks.TryGetValue(blockName, out var block))
            {
                counters.RecordMissingBlock(string.IsNullOrWhiteSpace(blockName) ? "<unnamed>" : blockName);
                return;
            }

            if (!activeBlocks.Add(blockName))
            {
                counters.CyclicBlockCount++;
                return;
            }

            try
            {
                counters.RecordZ(insert.Location.Z * unitScaleMm);
                var blockStep = Matrix2D.Multiply(
                    Matrix2D.CreateTranslation(insert.Location.X, insert.Location.Y),
                    Matrix2D.Multiply(
                        Matrix2D.CreateRotationDegrees(insert.Rotation),
                        Matrix2D.CreateScale(insert.XScaleFactor, insert.YScaleFactor)));

                var combined = Matrix2D.Multiply(transform, blockStep);
                foreach (var sub in block.Entities)
                {
                    if (counters.EntityLimitReached || counters.VertexLimitReached)
                    {
                        break;
                    }

                    ExtractEntity(sub, combined, unitScaleMm, layerName, blocks, layerColors, mapper, options, counters, perLayerPolylines, activeBlocks, depth + 1);
                }
            }
            finally
            {
                activeBlocks.Remove(blockName);
            }

            return;
        }

        int remainingVertexBudget = Math.Max(0, MaxTotalVertices - counters.ExpandedVertexCount);
        var localPolys = ConvertEntityToPolylines(entity, options.CurveToleranceMm, unitScaleMm, remainingVertexBudget, counters);
        if (localPolys.Count == 0) return;

        string? colorHex = null;
        if (entity.Color.IsIndex && entity.Color.RawValue is > 0 and < 256)
            colorHex = ColorLayerMapper.AciColorToHex(entity.Color.RawValue);
        else if (layerColors.TryGetValue(layerName, out var layerHex))
            colorHex = layerHex;

        Guid targetLayerId = mapper.ResolveLayerForDxf(layerName, colorHex);
        if (!perLayerPolylines.TryGetValue(targetLayerId, out var list))
        {
            list = new List<Polyline2D>();
            perLayerPolylines[targetLayerId] = list;
        }

        foreach (var p in localPolys)
        {
            if (p.Points.Count > MaxTotalVertices - counters.ExpandedVertexCount)
            {
                counters.VertexLimitReached = true;
                break;
            }

            counters.ExpandedVertexCount += p.Points.Count;
            list.Add(p.Transform(transform));
        }
    }

    private static List<Polyline2D> ConvertEntityToPolylines(
        DxfEntity entity,
        double tolMm,
        double unitScaleMm,
        int remainingVertexBudget,
        DxfValidationCounters counters)
    {
        var list = new List<Polyline2D>();

        switch (entity)
        {
            case DxfLine line:
                counters.RecordZ(line.P1.Z * unitScaleMm);
                counters.RecordZ(line.P2.Z * unitScaleMm);
                var p1 = new Point2D(line.P1.X, line.P1.Y);
                var p2 = new Point2D(line.P2.X, line.P2.Y);
                if (!IsFinite(p1) || !IsFinite(p2) || p1.DistanceSquaredTo(p2) < 1e-12)
                {
                    counters.DegenerateCount++;
                    break;
                }
                if (remainingVertexBudget < 2)
                {
                    counters.VertexLimitReached = true;
                    break;
                }
                list.Add(new Polyline2D(new[] { p1, p2 }, isClosed: false));
                break;

            case DxfLwPolyline lw:
                counters.RecordZ(lw.Elevation * unitScaleMm);
                if (lw.Vertices.Count < 2)
                {
                    counters.DegenerateCount++;
                    break;
                }
                var lwVerts = lw.Vertices.Select(v => (new Point2D(v.X, v.Y), v.Bulge)).ToList();
                if (lwVerts.Any(v => !IsFinite(v.Item1) || !double.IsFinite(v.Bulge)))
                {
                    counters.DegenerateCount++;
                    break;
                }
                var lwPoly = TessellateBulgeVertices(lwVerts, lw.IsClosed, tolMm, remainingVertexBudget, counters);
                if (lwPoly != null) list.Add(lwPoly);
                break;

            case DxfPolyline pl:
                if (pl.Vertices.Count < 2)
                {
                    counters.DegenerateCount++;
                    break;
                }
                foreach (var v in pl.Vertices) counters.RecordZ(v.Location.Z * unitScaleMm);
                var plVerts = pl.Vertices.Select(v => (new Point2D(v.Location.X, v.Location.Y), v.Bulge)).ToList();
                if (plVerts.Any(v => !IsFinite(v.Item1) || !double.IsFinite(v.Bulge)))
                {
                    counters.DegenerateCount++;
                    break;
                }
                var plPoly = TessellateBulgeVertices(plVerts, pl.IsClosed, tolMm, remainingVertexBudget, counters);
                if (plPoly != null) list.Add(plPoly);
                break;

            case DxfArc arc:
                counters.RecordZ(arc.Center.Z * unitScaleMm);
                var arcCenter = new Point2D(arc.Center.X, arc.Center.Y);
                if (!IsFinite(arcCenter) || !double.IsFinite(arc.Radius) || arc.Radius <= 1e-6)
                {
                    counters.DegenerateCount++;
                    break;
                }
                var arcPoly = TessellateArc(
                    arcCenter,
                    arc.Radius,
                    arc.StartAngle,
                    arc.EndAngle,
                    isClosed: false,
                    tolMm,
                    remainingVertexBudget,
                    counters);
                if (arcPoly != null) list.Add(arcPoly);
                break;

            case DxfCircle circle:
                counters.RecordZ(circle.Center.Z * unitScaleMm);
                var circleCenter = new Point2D(circle.Center.X, circle.Center.Y);
                if (!IsFinite(circleCenter) || !double.IsFinite(circle.Radius) || circle.Radius <= 1e-6)
                {
                    counters.DegenerateCount++;
                    break;
                }
                var circlePoly = TessellateArc(
                    circleCenter,
                    circle.Radius,
                    0, 360,
                    isClosed: true,
                    tolMm,
                    remainingVertexBudget,
                    counters);
                if (circlePoly != null) list.Add(circlePoly);
                break;

            case DxfEllipse ellipse:
                counters.RecordZ(ellipse.Center.Z * unitScaleMm);
                var elCenter = new Point2D(ellipse.Center.X, ellipse.Center.Y);
                double majorLen = Math.Sqrt(ellipse.MajorAxis.X * ellipse.MajorAxis.X + ellipse.MajorAxis.Y * ellipse.MajorAxis.Y);
                if (!IsFinite(elCenter) || !double.IsFinite(majorLen) || majorLen <= 1e-6 || ellipse.MinorAxisRatio <= 1e-6)
                {
                    counters.DegenerateCount++;
                    break;
                }
                var ellipsePoly = TessellateEllipse(ellipse, tolMm, remainingVertexBudget, counters);
                if (ellipsePoly != null) list.Add(ellipsePoly);
                break;

            case DxfSpline spline:
                foreach (var cp in spline.ControlPoints) counters.RecordZ(cp.Point.Z * unitScaleMm);
                foreach (var fp in spline.FitPoints) counters.RecordZ(fp.Z * unitScaleMm);
                var splinePoly = TessellateSpline(spline, remainingVertexBudget, counters);
                if (splinePoly != null) list.Add(splinePoly);
                break;

            default:
                counters.RecordUnsupported(entity.EntityTypeString);
                break;
        }

        return list;
    }

    private static bool IsFinite(Point2D pt) => double.IsFinite(pt.X) && double.IsFinite(pt.Y);

    private static Polyline2D? TessellateBulgeVertices(
        List<(Point2D Pt, double Bulge)> verts,
        bool isClosed,
        double tolMm,
        int maxVertices,
        DxfValidationCounters counters)
    {
        var pts = new List<Point2D>();
        int segCount = isClosed ? verts.Count : verts.Count - 1;

        for (int i = 0; i < segCount; i++)
        {
            var (p1, bulge) = verts[i];
            var p2 = verts[(i + 1) % verts.Count].Pt;
            if (pts.Count == 0 || pts[^1].DistanceSquaredTo(p1) > 1e-10)
            {
                if (pts.Count >= maxVertices)
                {
                    counters.VertexLimitReached = true;
                    return null;
                }

                pts.Add(p1);
            }

            if (Math.Abs(bulge) > 1e-6 && p1.DistanceTo(p2) > 1e-6)
            {
                double theta = 4.0 * Math.Atan(bulge);
                double chord = p1.DistanceTo(p2);
                double r = chord / (2.0 * Math.Abs(Math.Sin(theta * 0.5)));
                double sagitta = r * (1.0 - Math.Cos(theta * 0.5));
                int steps = Math.Clamp((int)Math.Ceiling(Math.Abs(theta) / (2.0 * Math.Acos(Math.Clamp(1.0 - Math.Min(tolMm, 0.05) / Math.Max(r, 0.1), -1, 1)))), 4, 128);
                if (sagitta < tolMm * 0.25) steps = Math.Min(steps, 4);

                if (steps - 1 > maxVertices - pts.Count)
                {
                    counters.VertexLimitReached = true;
                    return null;
                }

                var mid = new Point2D((p1.X + p2.X) * 0.5, (p1.Y + p2.Y) * 0.5);
                double dx = p2.X - p1.X;
                double dy = p2.Y - p1.Y;
                double distCenter = Math.Sqrt(Math.Max(0, r * r - (chord * 0.5) * (chord * 0.5)));
                double nx = -dy / chord;
                double ny = dx / chord;
                double sign = bulge > 0 ? 1.0 : -1.0;
                double factor = Math.Abs(theta) > Math.PI ? -sign : sign;
                var center = new Point2D(mid.X + factor * nx * distCenter, mid.Y + factor * ny * distCenter);

                double startAngle = Math.Atan2(p1.Y - center.Y, p1.X - center.X);
                for (int s = 1; s < steps; s++)
                {
                    double a = startAngle + theta * (s / (double)steps);
                    pts.Add(new Point2D(center.X + r * Math.Cos(a), center.Y + r * Math.Sin(a)));
                }
            }
        }

        if (!isClosed)
        {
            if (pts.Count >= maxVertices)
            {
                counters.VertexLimitReached = true;
                return null;
            }

            pts.Add(verts[^1].Pt);
        }

        return new Polyline2D(pts, isClosed);
    }

    private static Polyline2D? TessellateArc(
        Point2D center,
        double radius,
        double startDeg,
        double endDeg,
        bool isClosed,
        double tolMm,
        int maxVertices,
        DxfValidationCounters counters)
    {
        double sweep = isClosed ? 360.0 : endDeg - startDeg;
        if (!isClosed && sweep <= 0) sweep += 360.0;

        double r = Math.Max(radius, 0.01);
        double stepRad = 2.0 * Math.Acos(Math.Clamp(1.0 - Math.Min(tolMm, 0.05) / r, -1, 1));
        int steps = Math.Clamp((int)Math.Ceiling((sweep * Math.PI / 180.0) / Math.Max(stepRad, 0.01)), isClosed ? 16 : 6, 360);

        int limit = isClosed ? steps : steps + 1;
        if (limit > maxVertices)
        {
            counters.VertexLimitReached = true;
            return null;
        }

        var pts = new List<Point2D>(limit);
        for (int i = 0; i < limit; i++)
        {
            double deg = startDeg + sweep * (i / (double)steps);
            double rad = deg * Math.PI / 180.0;
            pts.Add(new Point2D(center.X + r * Math.Cos(rad), center.Y + r * Math.Sin(rad)));
        }

        return new Polyline2D(pts, isClosed);
    }

    private static Polyline2D? TessellateEllipse(
        DxfEllipse el,
        double tolMm,
        int maxVertices,
        DxfValidationCounters counters)
    {
        double a = Math.Sqrt(el.MajorAxis.X * el.MajorAxis.X + el.MajorAxis.Y * el.MajorAxis.Y);
        double b = a * el.MinorAxisRatio;
        double rot = Math.Atan2(el.MajorAxis.Y, el.MajorAxis.X);
        double cosR = Math.Cos(rot);
        double sinR = Math.Sin(rot);

        double start = el.StartParameter;
        double end = el.EndParameter;
        if (end <= start) end += 2.0 * Math.PI;
        bool isClosed = Math.Abs((end - start) - 2.0 * Math.PI) < 1e-4;

        int steps = Math.Clamp((int)Math.Ceiling((end - start) * Math.Max(a, b) / Math.Max(tolMm, 0.05) * 0.25), 24, 360);
        int limit = isClosed ? steps : steps + 1;
        if (limit > maxVertices)
        {
            counters.VertexLimitReached = true;
            return null;
        }

        var pts = new List<Point2D>(limit);
        for (int i = 0; i < limit; i++)
        {
            double t = start + (end - start) * (i / (double)steps);
            double lx = a * Math.Cos(t);
            double ly = b * Math.Sin(t);
            double wx = el.Center.X + lx * cosR - ly * sinR;
            double wy = el.Center.Y + lx * sinR + ly * cosR;
            pts.Add(new Point2D(wx, wy));
        }

        return new Polyline2D(pts, isClosed);
    }

    private static Polyline2D? TessellateSpline(
        DxfSpline spline,
        int maxVertices,
        DxfValidationCounters counters)
    {
        var ctrl = spline.ControlPoints.Select(p => new Point2D(p.Point.X, p.Point.Y)).Where(IsFinite).ToList();
        if (ctrl.Count < 2)
        {
            var fit = spline.FitPoints.Select(p => new Point2D(p.X, p.Y)).Where(IsFinite).ToList();
            if (fit.Count >= 2)
            {
                if (fit.Count > maxVertices)
                {
                    counters.VertexLimitReached = true;
                    return null;
                }

                counters.SplineFallbackCount++;
                return new Polyline2D(fit, spline.IsClosed);
            }

            counters.DegenerateCount++;
            return null;
        }

        int degree = Math.Clamp(spline.DegreeOfCurve, 1, ctrl.Count - 1);
        var knots = spline.KnotValues.ToList();
        if (knots.Count != ctrl.Count + degree + 1)
        {
            counters.SplineFallbackCount++;
            knots = new List<double>(ctrl.Count + degree + 1);
            for (int i = 0; i <= degree; i++) knots.Add(0);
            int interior = ctrl.Count - degree - 1;
            for (int i = 1; i <= interior; i++) knots.Add(i);
            for (int i = 0; i <= degree; i++) knots.Add(interior + 1);
        }

        double uMin = knots[degree];
        double uMax = knots[ctrl.Count];
        if (uMax <= uMin)
        {
            if (ctrl.Count > maxVertices)
            {
                counters.VertexLimitReached = true;
                return null;
            }

            counters.SplineFallbackCount++;
            return new Polyline2D(ctrl, spline.IsClosed);
        }

        int samples = Math.Clamp(ctrl.Count * 12, 24, 512);
        if (samples + 1 > maxVertices)
        {
            counters.VertexLimitReached = true;
            return null;
        }

        var pts = new List<Point2D>(samples + 1);
        for (int i = 0; i <= samples; i++)
        {
            double u = i == samples ? uMax - 1e-9 : uMin + (uMax - uMin) * (i / (double)samples);
            pts.Add(EvaluateDeBoor(degree, ctrl, knots, u));
        }

        return new Polyline2D(pts, spline.IsClosed);
    }

    private static Point2D EvaluateDeBoor(int degree, List<Point2D> ctrl, List<double> knots, double u)
    {
        int n = ctrl.Count - 1;
        int k = degree;
        for (int i = degree; i <= n; i++)
        {
            if (u >= knots[i] && u < knots[i + 1])
            {
                k = i;
                break;
            }
        }

        var d = new Point2D[degree + 1];
        for (int j = 0; j <= degree; j++)
        {
            d[j] = ctrl[Math.Clamp(k - degree + j, 0, n)];
        }

        for (int r = 1; r <= degree; r++)
        {
            for (int j = degree; j >= r; j--)
            {
                int idx = k - degree + j;
                double denom = knots[idx + degree + 1 - r] - knots[idx];
                double alpha = Math.Abs(denom) < 1e-12 ? 0.0 : (u - knots[idx]) / denom;
                d[j] = new Point2D(
                    (1.0 - alpha) * d[j - 1].X + alpha * d[j].X,
                    (1.0 - alpha) * d[j - 1].Y + alpha * d[j].Y);
            }
        }

        return d[degree];
    }

    private static string DescribeDxfUnits(DxfUnits units, DxfLengthUnit unitlessDefault) => units switch
    {
        DxfUnits.Inches => "Inches",
        DxfUnits.Feet => "Feet",
        DxfUnits.Millimeters => "Millimeters",
        DxfUnits.Centimeters => "Centimeters",
        DxfUnits.Meters => "Meters",
        DxfUnits.Microns => "Microns",
        DxfUnits.Mils => "Mils",
        DxfUnits.Unitless => $"Unitless (assumed {unitlessDefault})",
        _ => $"{units} (assumed {unitlessDefault})"
    };

    private static double ResolveUnitScaleMm(DxfUnits units, DxfLengthUnit unitlessDefault) => units switch
    {
        DxfUnits.Inches => 25.4,
        DxfUnits.Feet => 304.8,
        DxfUnits.Millimeters => 1.0,
        DxfUnits.Centimeters => 10.0,
        DxfUnits.Meters => 1000.0,
        DxfUnits.Microns => 0.001,
        DxfUnits.Mils => 0.0254,
        _ => unitlessDefault switch
        {
            DxfLengthUnit.Inches => 25.4,
            DxfLengthUnit.Centimeters => 10.0,
            DxfLengthUnit.Meters => 1000.0,
            _ => 1.0
        }
    };

    private sealed class DxfValidationCounters
    {
        public int TextCount { get; set; }
        public int HatchCount { get; set; }
        public int ImageCount { get; set; }
        public int AnnotationCount { get; set; }
        public int BlockDepthExceededCount { get; set; }
        public int CyclicBlockCount { get; set; }
        public int ExpandedEntityCount { get; set; }
        public bool EntityLimitReached { get; set; }
        public int ExpandedVertexCount { get; set; }
        public bool VertexLimitReached { get; set; }
        public int SplineFallbackCount { get; set; }
        public int DegenerateCount { get; set; }
        public Dictionary<string, int> OtherUnsupportedCounts { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> MissingBlockCounts { get; } = new(StringComparer.OrdinalIgnoreCase);

        public double MinZMm { get; private set; } = double.PositiveInfinity;
        public double MaxZMm { get; private set; } = double.NegativeInfinity;
        public double ZSpanMm => HasZPoints ? MaxZMm - MinZMm : 0;
        public bool HasZVariation => HasZPoints && (MaxZMm - MinZMm) > 0.1;
        private bool HasZPoints => double.IsFinite(MinZMm) && double.IsFinite(MaxZMm);

        public void RecordZ(double zMm)
        {
            if (!double.IsFinite(zMm)) return;
            if (zMm < MinZMm) MinZMm = zMm;
            if (zMm > MaxZMm) MaxZMm = zMm;
        }

        public void RecordMissingBlock(string blockName)
        {
            MissingBlockCounts[blockName] = MissingBlockCounts.TryGetValue(blockName, out int c) ? c + 1 : 1;
        }

        public void RecordUnsupported(string? rawType)
        {
            string type = (rawType ?? "UNKNOWN").Trim().ToUpperInvariant();
            switch (type)
            {
                case "TEXT" or "MTEXT":
                    TextCount++;
                    break;
                case "HATCH":
                    HatchCount++;
                    break;
                case "IMAGE" or "WIPEOUT" or "OLEFRAME" or "OLE2FRAME" or "UNDERLAY" or "PDFUNDERLAY" or "DGNUNDERLAY" or "DWFUNDERLAY":
                    ImageCount++;
                    break;
                case "DIMENSION" or "LEADER" or "MLEADER" or "TOLERANCE" or "ATTDEF" or "ATTRIB":
                    AnnotationCount++;
                    break;
                default:
                    OtherUnsupportedCounts[type] = OtherUnsupportedCounts.TryGetValue(type, out int c) ? c + 1 : 1;
                    break;
            }
        }
    }

    private sealed class BoundedReadStream(Stream inner, long maxBytes) : Stream
    {
        private readonly Stream _inner = inner;
        private readonly long _maxBytes = maxBytes;
        private long _bytesRead;

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => _bytesRead;
            set => throw new NotSupportedException();
        }

        public override void Flush() => _inner.Flush();

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = _inner.Read(buffer, offset, count);
            AccountBytes(read);
            return read;
        }

        public override int Read(Span<byte> buffer)
        {
            int read = _inner.Read(buffer);
            AccountBytes(read);
            return read;
        }

        public override int ReadByte()
        {
            int value = _inner.ReadByte();
            if (value != -1)
            {
                AccountBytes(1);
            }

            return value;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private void AccountBytes(int read)
        {
            if (read <= 0)
            {
                return;
            }

            _bytesRead += read;
            if (_bytesRead > _maxBytes)
            {
                throw new InvalidDataException(FormatMaxSizeExceededMessage(_maxBytes));
            }
        }
    }
}
