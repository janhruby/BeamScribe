using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Toolpath;

internal static class ToolpathJobStatistics
{
    public static void PopulateStatisticsAndWarnings(
        ToolpathJob job,
        LaserDocument document,
        MachineProfile profile,
        double travelSpeed,
        CancellationToken cancellationToken)
    {
        var bounds = Rect2D.Empty;
        double cutDist = 0;
        double travelDist = 0;
        double totalMinutes = 0;

        for (int i = 0; i < job.Moves.Count; i++)
        {
            if ((i & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            var m = job.Moves[i];
            double len = m.Length;
            if (!m.IsTravel)
            {
                bounds = bounds.Union(Rect2D.FromPoints([m.Start, m.End]));
                cutDist += len;
                totalMinutes += len / Math.Max(1.0, m.FeedRate);
            }
            else
            {
                travelDist += len;
                totalMinutes += len / travelSpeed;
            }
        }

        job.Bounds = bounds;
        job.TotalCutDistanceMm = cutDist;
        job.TotalTravelDistanceMm = travelDist;
        job.EstimatedDuration = EstimateDurationFromMinutes(totalMinutes, out bool durationClamped);
        if (durationClamped)
        {
            job.Warnings.Add("Estimated duration exceeds the maximum representable range and was clamped.");
        }

        if (document.OriginMode == OriginMode.AbsoluteCoords && !bounds.IsEmpty)
        {
            if (bounds.MinX < -1e-3 || bounds.MinY < -1e-3 ||
                bounds.MaxX > profile.WorkAreaWidthMm + 1e-3 ||
                bounds.MaxY > profile.WorkAreaHeightMm + 1e-3)
            {
                job.Warnings.Add($"Toolpath extends outside {profile.WorkAreaWidthMm:0.#}x{profile.WorkAreaHeightMm:0.#} mm work area.");
            }
        }
    }

    public static TimeSpan EstimateDurationFromMinutes(double totalMinutes, out bool wasClamped)
    {
        wasClamped = false;
        if (double.IsNaN(totalMinutes) || totalMinutes <= 0)
        {
            return TimeSpan.Zero;
        }

        double estimatedMinutes = totalMinutes * 1.12; // +12% acceleration overhead
        if (!double.IsFinite(estimatedMinutes))
        {
            wasClamped = true;
            return TimeSpan.MaxValue;
        }

        double estimatedTicks = estimatedMinutes * TimeSpan.TicksPerMinute;
        if (!double.IsFinite(estimatedTicks) || estimatedTicks >= long.MaxValue)
        {
            wasClamped = true;
            return TimeSpan.MaxValue;
        }

        // Guard the narrow floating-point boundary near TimeSpan.MaxValue.TotalMinutes
        // where TimeSpan.FromMinutes' internal rounding could still overflow.
        if (estimatedMinutes >= TimeSpan.MaxValue.TotalMinutes - 1.0)
        {
            return TimeSpan.FromTicks((long)estimatedTicks);
        }

        return TimeSpan.FromMinutes(estimatedMinutes);
    }
}
