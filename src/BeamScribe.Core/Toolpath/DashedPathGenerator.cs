using System;
using System.Collections.Generic;
using BeamScribe.Core.Geometry;

namespace BeamScribe.Core.Toolpath;

public static class DashedPathGenerator
{
    public const double MinDashLengthMm = 0.1;

    public static List<Polyline2D> SplitIntoDashes(Polyline2D poly, double dashLengthMm, double dashGapMm)
    {
        var result = new List<Polyline2D>();
        if (poly.Points.Count < 2 || (poly.IsClosed && poly.Points.Count < 3))
        {
            return result;
        }

        double dashLen = Math.Max(MinDashLengthMm, double.IsFinite(dashLengthMm) ? dashLengthMm : 3.0);
        double gapLen = double.IsFinite(dashGapMm) ? Math.Max(0.0, dashGapMm) : 0.0;

        if (gapLen <= 1e-4)
        {
            result.Add(poly.Clone());
            return result;
        }

        const double eps = 1e-6;
        bool inDash = true;
        double remaining = dashLen;
        var currentDash = new List<Point2D>();

        int edgeCount = poly.IsClosed ? poly.Points.Count : poly.Points.Count - 1;
        for (int i = 0; i < edgeCount; i++)
        {
            var a = poly.Points[i];
            var b = poly.Points[(i + 1) % poly.Points.Count];
            double edgeLen = a.DistanceTo(b);
            if (edgeLen <= eps) continue;

            double edgePos = 0.0;
            while (edgePos < edgeLen - eps)
            {
                double step = Math.Min(edgeLen - edgePos, remaining);
                double t0 = edgePos / edgeLen;
                double t1 = (edgePos + step) / edgeLen;

                var p0 = new Point2D(a.X + (b.X - a.X) * t0, a.Y + (b.Y - a.Y) * t0);
                var p1 = new Point2D(a.X + (b.X - a.X) * t1, a.Y + (b.Y - a.Y) * t1);

                if (inDash)
                {
                    if (currentDash.Count == 0 || currentDash[^1].DistanceTo(p0) > 1e-5)
                    {
                        currentDash.Add(p0);
                    }
                    if (currentDash[^1].DistanceTo(p1) > 1e-5)
                    {
                        currentDash.Add(p1);
                    }
                }

                edgePos += step;
                remaining -= step;

                if (remaining <= eps)
                {
                    if (inDash)
                    {
                        FlushDash(result, currentDash);
                        inDash = false;
                        remaining = gapLen;
                    }
                    else
                    {
                        inDash = true;
                        remaining = dashLen;
                    }
                }
            }
        }

        if (inDash && currentDash.Count >= 2)
        {
            FlushDash(result, currentDash);
        }

        return result;
    }

    private static void FlushDash(List<Polyline2D> result, List<Point2D> currentDash)
    {
        if (currentDash.Count >= 2)
        {
            var dash = new Polyline2D(currentDash, isClosed: false);
            if (dash.Length() > 1e-4)
            {
                result.Add(dash);
            }
        }
        currentDash.Clear();
    }
}
