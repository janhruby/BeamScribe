using System.Collections.ObjectModel;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Toolpath;
using SkiaSharp;

namespace BeamScribe.Core.Models;

internal static class TextOutlineBuilder
{
    public static ReadOnlyCollection<Polyline2D> BuildOutlines(
        string text,
        string fontFamily,
        double fontSizeMm,
        bool isBold,
        bool isItalic,
        double toleranceMm,
        ReadOnlyCollection<Polyline2D> emptyPolylines)
    {
        var slant = isItalic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright;
        var weight = isBold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal;
        using var typeface = SKTypeface.FromFamilyName(fontFamily, weight, SKFontStyleWidth.Normal, slant)
                             ?? SKTypeface.Default;
        double boundedFontSizeMm = ToolpathLimits.ClampFontSizeMm(fontSizeMm);
        string boundedText = ToolpathLimits.TruncateText(text);
        using var font = new SKFont(typeface, (float)boundedFontSizeMm);
        using var path = font.GetTextPath(boundedText, SKPoint.Empty);
        if (path == null || path.IsEmpty)
        {
            return emptyPolylines;
        }

        var raw = PathFlattener.FlattenSKPath(path, toleranceMm);
        if (raw.Count == 0)
        {
            return emptyPolylines;
        }

        // Skia text path has Y pointing down (negative Y above baseline).
        // Flip Y around Y=0 and shift so local bounds start at (0, 0).
        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        foreach (var poly in raw)
        {
            foreach (var p in poly.Points)
            {
                double flippedY = -p.Y;
                if (p.X < minX) minX = p.X;
                if (flippedY < minY) minY = flippedY;
            }
        }

        if (double.IsInfinity(minX))
        {
            return emptyPolylines;
        }

        var flipped = new Polyline2D[raw.Count];
        for (int pIdx = 0; pIdx < raw.Count; pIdx++)
        {
            var poly = raw[pIdx];
            var srcPts = poly.Points;
            var pts = new Point2D[srcPts.Count];
            for (int i = 0; i < srcPts.Count; i++)
            {
                var p = srcPts[i];
                pts[i] = new Point2D(p.X - minX, -p.Y - minY);
            }
            flipped[pIdx] = new Polyline2D(pts, poly.IsClosed, takeOwnership: true);
        }

        return Array.AsReadOnly(flipped);
    }
}
