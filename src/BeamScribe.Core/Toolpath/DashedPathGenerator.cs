using System;
using System.Collections.Generic;
using BeamScribe.Core.Geometry;

namespace BeamScribe.Core.Toolpath;

public static class DashedPathGenerator
{
    public const double MinDashLengthMm = ToolpathLimits.MinDashLengthMm;

    public static List<Polyline2D> SplitIntoDashes(
        Polyline2D poly,
        double dashLengthMm,
        double dashGapMm,
        ToolpathLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(poly);
        var activeLimits = limits ?? ToolpathLimits.Default;

        activeLimits.ValidateFinite(dashLengthMm, nameof(dashLengthMm));
        activeLimits.ValidateFinite(dashGapMm, nameof(dashGapMm));

        if (dashLengthMm > activeLimits.MaxDashLengthMm)
        {
            throw new ToolpathLimitExceededException(
                nameof(ToolpathLimits.MaxDashLengthMm),
                $"Dash length ({dashLengthMm:0.###} mm) exceeds the maximum allowed limit of {activeLimits.MaxDashLengthMm:0.###} mm.");
        }

        if (dashGapMm > activeLimits.MaxDashGapMm)
        {
            throw new ToolpathLimitExceededException(
                nameof(ToolpathLimits.MaxDashGapMm),
                $"Dash gap ({dashGapMm:0.###} mm) exceeds the maximum allowed limit of {activeLimits.MaxDashGapMm:0.###} mm.");
        }

        activeLimits.ValidatePolyline(poly);

        if (poly.Points.Count < 2 || (poly.IsClosed && poly.Points.Count < 3))
        {
            return new List<Polyline2D>();
        }

        double dashLen = Math.Max(MinDashLengthMm, dashLengthMm);
        double gapLen = Math.Max(ToolpathLimits.MinDashGapMm, dashGapMm);

        if (gapLen <= 1e-4)
        {
            return new List<Polyline2D> { poly.Clone() };
        }

        const double eps = 1e-6;
        double cycleLen = dashLen + gapLen;
        int edgeCount = poly.IsClosed ? poly.Points.Count : poly.Points.Count - 1;

        double totalLen = 0.0;
        for (int i = 0; i < edgeCount; i++)
        {
            var a = poly.Points[i];
            var b = poly.Points[(i + 1) % poly.Points.Count];
            double edgeLen = a.DistanceTo(b);
            if (!double.IsFinite(edgeLen))
            {
                activeLimits.ValidateDashCount(double.PositiveInfinity);
            }
            totalLen += edgeLen;
        }

        double estimatedDashes = Math.Ceiling(totalLen / cycleLen);
        activeLimits.ValidateDashCount(estimatedDashes);

        var result = new List<Polyline2D>();
        bool inDash = true;
        double remaining = dashLen;
        var currentDash = new List<Point2D>();

        double maxStepsCap = (double)activeLimits.MaxDashesPerPolyline * 2.0 + 2.0;
        for (int i = 0; i < edgeCount; i++)
        {
            var a = poly.Points[i];
            var b = poly.Points[(i + 1) % poly.Points.Count];
            double edgeLen = a.DistanceTo(b);
            if (edgeLen <= eps) continue;

            double rawEdgeSteps = Math.Ceiling(edgeLen / cycleLen) * 2.0 + 2.0;
            if (!double.IsFinite(rawEdgeSteps) || rawEdgeSteps > maxStepsCap)
            {
                activeLimits.ValidateDashCount(double.PositiveInfinity);
            }
            int maxEdgeSteps = (int)rawEdgeSteps;

            double edgePos = 0.0;
            for (int stepIndex = 0; stepIndex < maxEdgeSteps && edgePos < edgeLen - eps; stepIndex++)
            {
                double step = Math.Min(edgeLen - edgePos, remaining);
                double nextPos = edgePos + step;
                if (nextPos <= edgePos)
                {
                    break;
                }

                double t0 = edgePos / edgeLen;
                double t1 = nextPos / edgeLen;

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

                edgePos = nextPos;
                remaining -= step;

                if (remaining <= eps)
                {
                    if (inDash)
                    {
                        FlushDash(result, currentDash, activeLimits);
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
            FlushDash(result, currentDash, activeLimits);
        }

        return result;
    }

    private static void FlushDash(List<Polyline2D> result, List<Point2D> currentDash, ToolpathLimits limits)
    {
        if (currentDash.Count >= 2)
        {
            var dash = new Polyline2D(currentDash, isClosed: false);
            if (dash.Length() > 1e-4)
            {
                limits.ValidateDashCount(result.Count + 1);
                result.Add(dash);
            }
        }
        currentDash.Clear();
    }
}
