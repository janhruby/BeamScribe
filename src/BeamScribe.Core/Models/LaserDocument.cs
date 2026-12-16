using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using BeamScribe.Core.Geometry;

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
        var engraveLayer = new LaserLayer
        {
            Name = "01 - Line Engrave",
            ColorHex = "#2563EB",
            Order = 1,
            Mode = LaserOperationMode.Line,
            SpeedMmPerMin = 1500,
            PowerPercent = 40,
            Passes = 1
        };
        var fillLayer = new LaserLayer
        {
            Name = "02 - Fill Engrave",
            ColorHex = "#059669",
            Order = 2,
            Mode = LaserOperationMode.Fill,
            SpeedMmPerMin = 2000,
            PowerPercent = 45,
            Passes = 1,
            HatchIntervalMm = 0.12,
            OverscanMm = 2.5
        };

        return new LaserDocument
        {
            Layers = new List<LaserLayer> { cutLayer, engraveLayer, fillLayer }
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

    public string SerializeToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static LaserDocument DeserializeFromJson(string json)
    {
        var doc = JsonSerializer.Deserialize<LaserDocument>(json, JsonOptions)
                  ?? CreateDefault();
        if (doc.Layers.Count == 0)
        {
            doc.EnsureDefaultLayer();
        }
        return doc;
    }
}
