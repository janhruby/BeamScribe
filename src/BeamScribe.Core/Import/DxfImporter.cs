using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using IxMilia.Dxf;
using IxMilia.Dxf.Blocks;
using IxMilia.Dxf.Entities;

namespace BeamScribe.Core.Import;

public sealed class DxfImporter : IDxfImporter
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

    public ImportResult ImportDxf(DxfFile dxf, string groupName, LaserDocument document, ImportOptions? options = null)
    {
        options ??= new ImportOptions();
        var mapper = new ColorLayerMapper(document, options);
        var counters = new DxfValidationCounters();

        var rawUnits = dxf.Header.DefaultDrawingUnits;
        double unitScaleMm = DxfUnitResolver.ResolveUnitScaleMm(rawUnits, options.DefaultUnitlessDxfUnit);
        string detectedUnits = DxfUnitResolver.DescribeDxfUnits(rawUnits, options.DefaultUnitlessDxfUnit);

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
            if (counters.EntityLimitReached || counters.VertexLimitReached) break;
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

        DxfIssueReporter.EmitIssues(result, rawUnits, options.DefaultUnitlessDxfUnit, counters);
        ImportValidator.Validate(
            result,
            document,
            options,
            fileFormat: FileFormat,
            detectedUnits: detectedUnits,
            degenerateEntityCount: counters.DegenerateCount);

        return result;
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
        if (counters.VertexLimitReached) return;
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
            ExtractInsert(insert, transform, unitScaleMm, layerName, blocks, layerColors, mapper, options, counters, perLayerPolylines, activeBlocks, depth);
            return;
        }

        int remainingVertexBudget = Math.Max(0, MaxTotalVertices - counters.ExpandedVertexCount);
        var localPolys = DxfEntityTessellator.ConvertEntityToPolylines(entity, options.CurveToleranceMm, unitScaleMm, remainingVertexBudget, counters);
        if (localPolys.Count == 0) return;

        string? colorHex = null;
        if (entity.Color.IsIndex && entity.Color.RawValue is > 0 and < 256)
            colorHex = ColorLayerMapper.AciColorToHex(entity.Color.RawValue);
        else if (layerColors.TryGetValue(layerName, out var layerHex))
            colorHex = layerHex;

        Guid targetLayerId = mapper.ResolveLayerForDxf(layerName, colorHex);
        if (!perLayerPolylines.TryGetValue(targetLayerId, out var list))
        {
            list = [];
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

    private void ExtractInsert(
        DxfInsert insert,
        Matrix2D transform,
        double unitScaleMm,
        string layerName,
        Dictionary<string, DxfBlock> blocks,
        Dictionary<string, string> layerColors,
        ColorLayerMapper mapper,
        ImportOptions options,
        DxfValidationCounters counters,
        Dictionary<Guid, List<Polyline2D>> perLayerPolylines,
        HashSet<string> activeBlocks,
        int depth)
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
                if (counters.EntityLimitReached || counters.VertexLimitReached) break;
                ExtractEntity(sub, combined, unitScaleMm, layerName, blocks, layerColors, mapper, options, counters, perLayerPolylines, activeBlocks, depth + 1);
            }
        }
        finally
        {
            activeBlocks.Remove(blockName);
        }
    }
}
