using BeamScribe.Core.Geometry;
using IxMilia.Dxf.Entities;

namespace BeamScribe.Core.Import;

internal static class DxfEntityTessellator
{
    public static List<Polyline2D> ConvertEntityToPolylines(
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
                list.Add(new Polyline2D([p1, p2], isClosed: false));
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
                var arcPoly = TessellateArc(arcCenter, arc.Radius, arc.StartAngle, arc.EndAngle, isClosed: false, tolMm, remainingVertexBudget, counters);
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
                var circlePoly = TessellateArc(circleCenter, circle.Radius, 0, 360, isClosed: true, tolMm, remainingVertexBudget, counters);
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
                var splinePoly = DxfSplineEvaluator.TessellateSpline(spline, remainingVertexBudget, counters);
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
}
