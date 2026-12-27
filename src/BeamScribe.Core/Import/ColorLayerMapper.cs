using System.Globalization;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Import;

public sealed class ColorLayerMapper
{
    private readonly LaserDocument _doc;
    private readonly ImportOptions _options;
    private readonly Dictionary<string, LaserLayer> _byColorOrKey = new(StringComparer.OrdinalIgnoreCase);

    public List<LaserLayer> CreatedLayers { get; } = new();

    private static readonly string[] FallbackPalette =
    {
        "#DC2626", "#2563EB", "#059669", "#D97706", "#7C3AED",
        "#DB2777", "#0891B2", "#65A30D", "#EA580C", "#4F46E5"
    };

    public ColorLayerMapper(LaserDocument doc, ImportOptions options)
    {
        _doc = doc;
        _options = options;
    }

    public Guid ResolveLayerForSvg(string? strokeColorHex, string? fillColorHex, bool preferFill)
    {
        if (!_options.AutoMapLayers)
        {
            return GetTargetFallbackLayer().Id;
        }

        string color = NormalizeHex(preferFill ? fillColorHex : strokeColorHex)
                       ?? NormalizeHex(strokeColorHex)
                       ?? NormalizeHex(fillColorHex)
                       ?? "#2563EB";

        string key = $"svg:{color}:{(preferFill ? "fill" : "line")}";
        if (_byColorOrKey.TryGetValue(key, out var cached)) return cached.Id;

        var existing = _doc.Layers.FirstOrDefault(l =>
            string.Equals(l.ColorHex, color, StringComparison.OrdinalIgnoreCase) &&
            l.Mode == (preferFill ? LaserOperationMode.Fill : LaserOperationMode.Line));
        if (existing != null)
        {
            _byColorOrKey[key] = existing;
            return existing.Id;
        }

        int nextOrder = _doc.Layers.Count > 0 ? _doc.Layers.Max(l => l.Order) + 1 : 0;
        var created = new LaserLayer
        {
            Name = $"SVG {color}" + (preferFill ? " (Fill)" : ""),
            ColorHex = color,
            Order = nextOrder,
            Mode = preferFill ? LaserOperationMode.Fill : LaserOperationMode.Line,
            SpeedMmPerMin = preferFill ? 2000 : 600,
            PowerPercent = preferFill ? 45 : 80,
            Passes = 1
        };
        _doc.Layers.Add(created);
        CreatedLayers.Add(created);
        _byColorOrKey[key] = created;
        return created.Id;
    }

    public Guid ResolveLayerForDxf(string dxfLayerName, string? colorHex)
    {
        if (!_options.AutoMapLayers)
        {
            return GetTargetFallbackLayer().Id;
        }

        string name = string.IsNullOrWhiteSpace(dxfLayerName) ? "0" : dxfLayerName.Trim();
        string key = $"dxf:{name}";
        if (_byColorOrKey.TryGetValue(key, out var cached)) return cached.Id;

        var existingByName = _doc.Layers.FirstOrDefault(l =>
            string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existingByName != null)
        {
            _byColorOrKey[key] = existingByName;
            return existingByName.Id;
        }

        string resolvedColor = NormalizeHex(colorHex)
                               ?? FallbackPalette[_doc.Layers.Count % FallbackPalette.Length];

        int nextOrder = _doc.Layers.Count > 0 ? _doc.Layers.Max(l => l.Order) + 1 : 0;
        var created = new LaserLayer
        {
            Name = name == "0" ? "DXF Layer 0" : name,
            ColorHex = resolvedColor,
            Order = nextOrder,
            Mode = LaserOperationMode.Line,
            SpeedMmPerMin = 600,
            PowerPercent = 80,
            Passes = 1
        };
        _doc.Layers.Add(created);
        CreatedLayers.Add(created);
        _byColorOrKey[key] = created;
        return created.Id;
    }

    private LaserLayer GetTargetFallbackLayer()
    {
        if (_options.TargetLayerId.HasValue)
        {
            var found = _doc.GetLayer(_options.TargetLayerId.Value);
            if (found != null) return found;
        }
        return _doc.EnsureDefaultLayer();
    }

    public static string? NormalizeHex(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string s = raw.Trim().ToLowerInvariant();
        if (s is "none" or "transparent" or "currentcolor") return null;

        if (s.StartsWith('#'))
        {
            if (s.Length == 7 && int.TryParse(s[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
                return s.ToUpperInvariant();
            if (s.Length == 4)
            {
                char r = s[1], g = s[2], b = s[3];
                return $"#{r}{r}{g}{g}{b}{b}".ToUpperInvariant();
            }
            return null;
        }

        if (s.StartsWith("rgb(", StringComparison.Ordinal) && s.EndsWith(')'))
        {
            var parts = s[4..^1].Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length == 3 &&
                int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) &&
                int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int g) &&
                int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int b))
            {
                return $"#{Math.Clamp(r, 0, 255):X2}{Math.Clamp(g, 0, 255):X2}{Math.Clamp(b, 0, 255):X2}";
            }
        }

        return NamedColors.TryGetValue(s, out var hex) ? hex : null;
    }

    public static string AciColorToHex(int aci) => aci switch
    {
        1 => "#DC2626", // Red
        2 => "#CA8A04", // Yellow
        3 => "#16A34A", // Green
        4 => "#0891B2", // Cyan
        5 => "#2563EB", // Blue
        6 => "#C026D3", // Magenta
        7 => "#111827", // White/Black
        8 => "#6B7280", // Gray
        9 => "#9CA3AF",
        _ => FallbackPalette[Math.Abs(aci) % FallbackPalette.Length]
    };

    private static readonly Dictionary<string, string> NamedColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["black"] = "#000000",
        ["white"] = "#FFFFFF",
        ["red"] = "#DC2626",
        ["green"] = "#16A34A",
        ["lime"] = "#16A34A",
        ["blue"] = "#2563EB",
        ["yellow"] = "#CA8A04",
        ["cyan"] = "#0891B2",
        ["aqua"] = "#0891B2",
        ["magenta"] = "#C026D3",
        ["fuchsia"] = "#C026D3",
        ["orange"] = "#EA580C",
        ["purple"] = "#7C3AED",
        ["gray"] = "#6B7280",
        ["grey"] = "#6B7280",
        ["silver"] = "#9CA3AF",
        ["navy"] = "#1E3A8A",
        ["maroon"] = "#7F1D1D",
        ["teal"] = "#0F766E"
    };
}
