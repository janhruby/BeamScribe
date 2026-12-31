using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BeamScribe.Core.Geometry;

namespace BeamScribe.Core.Import;

internal static partial class SvgTransformAndLengthParser
{
    public const double PxToMm = 25.4 / 96.0;

    public static SvgViewportInfo ParseViewport(XElement root)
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

    public static (bool IsPhysical, bool IsPercent, string? UnitName) ClassifyLengthUnit(string? raw)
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

    public static double? ParseLengthToMm(string? raw, double percentBaseMm = 100.0)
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

    public static double? ParseLengthInUserUnits(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.TrimEnd().EndsWith('%'))
            return null;

        return ParseLengthToMm(raw) / PxToMm;
    }

    public static Matrix2D ParseTransform(string? raw)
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

    public static List<double> ParseNumberList(string? raw)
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
