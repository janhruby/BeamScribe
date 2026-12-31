using BeamScribe.Core.Geometry;
using IxMilia.Dxf.Entities;

namespace BeamScribe.Core.Import;

internal static class DxfSplineEvaluator
{
    public static Polyline2D? TessellateSpline(
        DxfSpline spline,
        int maxVertices,
        DxfValidationCounters counters)
    {
        var ctrl = spline.ControlPoints.Select(p => new Point2D(p.Point.X, p.Point.Y)).Where(IsFinite).ToList();
        if (ctrl.Count < 2)
        {
            var fit = spline.FitPoints.Select(p => new Point2D(p.X, p.Y)).Where(IsFinite).ToList();
            if (fit.Count >= 2)
            {
                if (fit.Count > maxVertices)
                {
                    counters.VertexLimitReached = true;
                    return null;
                }

                counters.SplineFallbackCount++;
                return new Polyline2D(fit, spline.IsClosed);
            }

            counters.DegenerateCount++;
            return null;
        }

        int degree = Math.Clamp(spline.DegreeOfCurve, 1, ctrl.Count - 1);
        var knots = spline.KnotValues.ToList();
        if (knots.Count != ctrl.Count + degree + 1)
        {
            counters.SplineFallbackCount++;
            knots = new List<double>(ctrl.Count + degree + 1);
            for (int i = 0; i <= degree; i++) knots.Add(0);
            int interior = ctrl.Count - degree - 1;
            for (int i = 1; i <= interior; i++) knots.Add(i);
            for (int i = 0; i <= degree; i++) knots.Add(interior + 1);
        }

        double uMin = knots[degree];
        double uMax = knots[ctrl.Count];
        if (uMax <= uMin)
        {
            if (ctrl.Count > maxVertices)
            {
                counters.VertexLimitReached = true;
                return null;
            }

            counters.SplineFallbackCount++;
            return new Polyline2D(ctrl, spline.IsClosed);
        }

        int samples = Math.Clamp(ctrl.Count * 12, 24, 512);
        if (samples + 1 > maxVertices)
        {
            counters.VertexLimitReached = true;
            return null;
        }

        var pts = new List<Point2D>(samples + 1);
        for (int i = 0; i <= samples; i++)
        {
            double u = i == samples ? uMax - 1e-9 : uMin + (uMax - uMin) * (i / (double)samples);
            pts.Add(EvaluateDeBoor(degree, ctrl, knots, u));
        }

        return new Polyline2D(pts, spline.IsClosed);
    }

    private static Point2D EvaluateDeBoor(int degree, List<Point2D> ctrl, List<double> knots, double u)
    {
        int n = ctrl.Count - 1;
        int k = degree;
        for (int i = degree; i <= n; i++)
        {
            if (u >= knots[i] && u < knots[i + 1])
            {
                k = i;
                break;
            }
        }

        var d = new Point2D[degree + 1];
        for (int j = 0; j <= degree; j++)
        {
            d[j] = ctrl[Math.Clamp(k - degree + j, 0, n)];
        }

        for (int r = 1; r <= degree; r++)
        {
            for (int j = degree; j >= r; j--)
            {
                int idx = k - degree + j;
                double denom = knots[idx + degree + 1 - r] - knots[idx];
                double alpha = Math.Abs(denom) < 1e-12 ? 0.0 : (u - knots[idx]) / denom;
                d[j] = new Point2D(
                    (1.0 - alpha) * d[j - 1].X + alpha * d[j].X,
                    (1.0 - alpha) * d[j - 1].Y + alpha * d[j].Y);
            }
        }

        return d[degree];
    }

    private static bool IsFinite(Point2D pt) => double.IsFinite(pt.X) && double.IsFinite(pt.Y);
}
