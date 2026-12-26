using Clipper2Lib;

namespace BeamScribe.Core.Geometry;

public static class Clipper2Helper
{
    /// <summary>
    /// 1 micrometer integer resolution per millimeter.
    /// </summary>
    public const double Scale = 1000.0;

    public static Path64 ToPath64(Polyline2D poly)
    {
        var path = new Path64(poly.Points.Count);
        foreach (var p in poly.Points)
        {
            path.Add(new Point64((long)Math.Round(p.X * Scale), (long)Math.Round(p.Y * Scale)));
        }
        return path;
    }

    public static Paths64 ToPaths64(IEnumerable<Polyline2D> polylines)
    {
        var paths = new Paths64();
        foreach (var poly in polylines)
        {
            if (poly.Points.Count >= 2)
            {
                paths.Add(ToPath64(poly));
            }
        }
        return paths;
    }

    public static Polyline2D ToPolyline2D(Path64 path, bool isClosed)
    {
        var pts = new List<Point2D>(path.Count);
        foreach (var p in path)
        {
            pts.Add(new Point2D(p.X / Scale, p.Y / Scale));
        }
        return new Polyline2D(pts, isClosed);
    }

    public static List<Polyline2D> ToPolylines2D(Paths64 paths, bool isClosed)
    {
        var list = new List<Polyline2D>(paths.Count);
        foreach (var path in paths)
        {
            if (path.Count >= (isClosed ? 3 : 2))
            {
                list.Add(ToPolyline2D(path, isClosed));
            }
        }
        return list;
    }

    public static Paths64 NormalizeClosedPolygons(IEnumerable<Polyline2D> closedPolylines)
    {
        var input = ToPaths64(closedPolylines);
        if (input.Count == 0) return new Paths64();
        return Clipper.Union(input, FillRule.EvenOdd);
    }

    public static Paths64 ApplyKerfOffset(Paths64 closedPolygons, double kerfMm)
    {
        if (closedPolygons.Count == 0 || Math.Abs(kerfMm) < 1e-5)
        {
            return closedPolygons;
        }

        // Normalize first so outer rings are CCW/positive and holes are opposite winding
        var normalized = Clipper.Union(closedPolygons, FillRule.EvenOdd);
        return ApplyKerfOffsetNormalized(normalized, kerfMm);
    }

    internal static Paths64 ApplyKerfOffsetNormalized(Paths64 normalizedPolygons, double kerfMm)
    {
        if (normalizedPolygons.Count == 0 || Math.Abs(kerfMm) < 1e-5)
        {
            return normalizedPolygons;
        }

        return Clipper.InflatePaths(normalizedPolygons, kerfMm * Scale, JoinType.Round, EndType.Polygon);
    }

    public static PolyTree64 BuildContainmentTree(Paths64 closedPolygons)
    {
        var tree = new PolyTree64();
        if (closedPolygons.Count == 0) return tree;

        var clipper = new Clipper64();
        clipper.AddSubject(closedPolygons);
        clipper.Execute(ClipType.Union, FillRule.EvenOdd, tree);
        return tree;
    }

    public static Paths64 ClipOpenScanlines(Paths64 closedPolygons, Paths64 openScanlines)
    {
        if (closedPolygons.Count == 0 || openScanlines.Count == 0)
        {
            return new Paths64();
        }

        var clipper = new Clipper64();
        clipper.AddOpenSubject(openScanlines);
        clipper.AddClip(closedPolygons);

        var closedSol = new Paths64();
        var openSol = new Paths64();
        clipper.Execute(ClipType.Intersection, FillRule.EvenOdd, closedSol, openSol);
        return openSol;
    }
}
