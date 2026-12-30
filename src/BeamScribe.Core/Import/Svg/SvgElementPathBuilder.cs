using System.Text;
using System.Xml.Linq;
using BeamScribe.Core.Toolpath;
using SkiaSharp;

namespace BeamScribe.Core.Import;

internal static class SvgElementPathBuilder
{
    public static SKPath? BuildPathForElement(XElement el, string localName, SvgValidationCounters counters)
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
                    double x = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("x")) ?? 0;
                    double y = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("y")) ?? 0;
                    double w = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("width")) ?? 0;
                    double h = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("height")) ?? 0;
                    if (w <= 0 || h <= 0)
                    {
                        counters.DegenerateCount++;
                        return null;
                    }

                    double? rxAttr = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("rx"));
                    double? ryAttr = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("ry"));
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
                    double cx = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("cx")) ?? 0;
                    double cy = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("cy")) ?? 0;
                    double r = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("r")) ?? 0;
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
                    double cx = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("cx")) ?? 0;
                    double cy = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("cy")) ?? 0;
                    double rx = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("rx")) ?? 0;
                    double ry = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("ry")) ?? 0;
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
                    double x1 = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("x1")) ?? 0;
                    double y1 = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("y1")) ?? 0;
                    double x2 = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("x2")) ?? 0;
                    double y2 = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("y2")) ?? 0;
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
                    var nums = SvgTransformAndLengthParser.ParseNumberList((string?)el.Attribute("points"));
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

                    double x = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("x")) ?? 0;
                    double y = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("y")) ?? 0;
                    if (!double.IsFinite(x)) x = 0;
                    if (!double.IsFinite(y)) y = 0;

                    string fontFamily = (string?)el.Attribute("font-family") ?? "Arial";
                    double fontSize = SvgTransformAndLengthParser.ParseLengthInUserUnits((string?)el.Attribute("font-size")) ?? 16.0;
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
}
