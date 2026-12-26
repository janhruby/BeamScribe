using System.Text.Json;
using System.Text.Json.Serialization;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Toolpath;

namespace BeamScribe.Core.Models;

public sealed class LaserDocument
{
    public int SchemaVersion { get; set; } = 1;
    public OriginMode OriginMode { get; set; } = OriginMode.AbsoluteCoords;
    public AnchorPoint JobAnchor { get; set; } = AnchorPoint.BottomLeft;
    public List<LaserLayer> Layers { get; set; } = new();
    public List<ShapeItem> Shapes { get; set; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static LaserDocument CreateDefault()
    {
        var cutLayer = new LaserLayer
        {
            Name = "00 - Cut",
            ColorHex = "#DC2626",
            Order = 0,
            Mode = LaserOperationMode.Line,
            SpeedMmPerMin = 400,
            PowerPercent = 90,
            Passes = 1
        };

        return new LaserDocument
        {
            Layers = new List<LaserLayer> { cutLayer }
        };
    }

    public LaserLayer? GetLayer(Guid layerId) => Layers.FirstOrDefault(l => l.Id == layerId);

    public LaserLayer EnsureDefaultLayer()
    {
        if (Layers.Count == 0)
        {
            var layer = new LaserLayer { Name = "00 - Cut", ColorHex = "#DC2626", Order = 0 };
            Layers.Add(layer);
        }
        return Layers.OrderBy(l => l.Order).First();
    }

    public LaserDocument Clone() => new()
    {
        SchemaVersion = SchemaVersion,
        OriginMode = OriginMode,
        JobAnchor = JobAnchor,
        Layers = Layers.Select(l => l.Clone()).ToList(),
        Shapes = Shapes.Select(s => s.CloneWithNewIds(preserveIds: true)).ToList()
    };

    public string SerializeToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static LaserDocument DeserializeFromJson(string json)
    {
        var doc = JsonSerializer.Deserialize<LaserDocument>(json, JsonOptions)
                  ?? CreateDefault();
        if (doc.Layers.Count == 0)
        {
            doc.EnsureDefaultLayer();
        }
        ValidateAndNormalizeLayers(doc.Layers);
        doc.Shapes ??= new List<ShapeItem>();
        ValidateShapes(doc.Shapes);
        return doc;
    }

    private static void ValidateShapes(List<ShapeItem> shapes)
    {
        var limits = ToolpathLimits.Default;
        foreach (var shape in shapes)
        {
            if (shape == null)
            {
                throw new InvalidDataException("Project contains a null shape entry.");
            }

            switch (shape)
            {
                case TextShape textShape:
                    try
                    {
                        limits.ValidateTextShape(textShape);
                    }
                    catch (ToolpathLimitExceededException ex)
                    {
                        throw new InvalidDataException(ex.Message, ex);
                    }
                    break;

                case GroupShape groupShape:
                    ValidateShapes(groupShape.Children);
                    break;
            }
        }
    }

    private static void ValidateAndNormalizeLayers(List<LaserLayer> layers)
    {
        var limits = ToolpathLimits.Default;
        foreach (var layer in layers)
        {
            if (layer == null)
            {
                throw new InvalidDataException("Project contains a null layer entry.");
            }

            try
            {
                limits.ValidateLayerForToolpath(layer);
            }
            catch (ToolpathLimitExceededException ex)
            {
                throw new InvalidDataException(ex.Message, ex);
            }

            layer.Passes = Math.Max(ToolpathLimits.MinPasses, layer.Passes);
            layer.HatchIntervalMm = Math.Max(ToolpathLimits.MinHatchIntervalMm, layer.HatchIntervalMm);
            layer.DashLengthMm = Math.Max(ToolpathLimits.MinDashLengthMm, layer.DashLengthMm);
            layer.DashGapMm = Math.Max(ToolpathLimits.MinDashGapMm, layer.DashGapMm);
            layer.OverscanMm = Math.Max(ToolpathLimits.MinOverscanMm, layer.OverscanMm);
        }
    }
}
