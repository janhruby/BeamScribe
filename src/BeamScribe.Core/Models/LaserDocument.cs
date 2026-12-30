using System.Text.Json;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Storage;

namespace BeamScribe.Core.Models;

public sealed class LaserDocument
{
    internal const int MaxShapeNestingDepth = LaserDocumentValidator.MaxShapeNestingDepth;

    public int SchemaVersion { get; set; } = 1;
    public OriginMode OriginMode { get; set; } = OriginMode.AbsoluteCoords;
    public AnchorPoint JobAnchor { get; set; } = AnchorPoint.BottomLeft;
    public List<LaserLayer> Layers { get; set; } = [];
    public List<ShapeItem> Shapes { get; set; } = [];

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
            Layers = [cutLayer]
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
        Layers = [.. Layers.Select(l => l.Clone())],
        Shapes = [.. Shapes.Select(s => s.CloneWithNewIds(preserveIds: true))]
    };

    public string SerializeToJson() => JsonSerializer.Serialize(this, BeamScribeJsonContext.Default.LaserDocument);

    public static LaserDocument DeserializeFromJson(string json)
    {
        var doc = JsonSerializer.Deserialize(json, BeamScribeJsonContext.Default.LaserDocument)
                  ?? CreateDefault();
        if (doc.Layers == null)
        {
            throw new InvalidDataException("Project contains a null Layers collection.");
        }
        if (doc.Shapes == null)
        {
            throw new InvalidDataException("Project contains a null Shapes collection.");
        }
        if (doc.Layers.Count == 0)
        {
            doc.EnsureDefaultLayer();
        }
        LaserDocumentValidator.ValidateAndNormalizeLayers(doc.Layers);
        LaserDocumentValidator.ValidateShapes(doc.Shapes);
        return doc;
    }

    internal static void ValidateShapes(List<ShapeItem> shapes, int depth = 0)
        => LaserDocumentValidator.ValidateShapes(shapes, depth);
}
