using BeamScribe.Core.Geometry;

namespace BeamScribe.Core.Toolpath;

internal static class PolylineMoveEmitter
{
    public static void ValidateOpenPolylinesMoveLowerBound(
        List<Polyline2D> openPolylines,
        int existingMoveCount,
        int passes,
        bool isDashed,
        ToolpathLimits limits,
        CancellationToken cancellationToken)
    {
        if (openPolylines.Count == 0) return;

        long minBurnMovesPerPass = 0;
        for (int i = 0; i < openPolylines.Count; i++)
        {
            if ((i & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();

            var pts = openPolylines[i].Points;
            if (pts.Count < 2) continue;

            if (isDashed)
            {
                double totalLen = 0;
                for (int j = 1; j < pts.Count; j++)
                {
                    totalLen += pts[j - 1].DistanceTo(pts[j]);
                    if (totalLen > 1e-4)
                    {
                        minBurnMovesPerPass++;
                        break;
                    }
                }
            }
            else
            {
                for (int j = 1; j < pts.Count; j++)
                {
                    if (pts[j - 1].DistanceTo(pts[j]) > 1e-5)
                    {
                        minBurnMovesPerPass++;
                    }
                }
            }

            limits.ValidateMoveCount(existingMoveCount + minBurnMovesPerPass * passes);
        }
    }

    public static void EmitPolylineMoves(
        ToolpathJob job,
        Polyline2D poly,
        ref Point2D headPos,
        double feed,
        int powerS,
        double travelSpeed,
        Guid layerId,
        ToolpathLimits limits)
    {
        if (poly.Points.Count < 2) return;

        var start = poly.Points[0];
        if (headPos.DistanceTo(start) > 1e-4)
        {
            limits.ValidateMoveCount(job.Moves.Count + 1L);
            job.Moves.Add(new ToolpathMove(
                headPos, start,
                IsTravel: true, IsOverscan: false,
                travelSpeed, 0, layerId));
        }

        var prev = start;
        for (int i = 1; i < poly.Points.Count; i++)
        {
            var next = poly.Points[i];
            if (prev.DistanceTo(next) > 1e-5)
            {
                limits.ValidateMoveCount(job.Moves.Count + 1L);
                job.Moves.Add(new ToolpathMove(
                    prev, next,
                    IsTravel: false, IsOverscan: false,
                    feed, powerS, layerId));
            }
            prev = next;
        }

        if (poly.IsClosed && prev.DistanceTo(start) > 1e-5)
        {
            limits.ValidateMoveCount(job.Moves.Count + 1L);
            job.Moves.Add(new ToolpathMove(
                prev, start,
                IsTravel: false, IsOverscan: false,
                feed, powerS, layerId));
            prev = start;
        }

        headPos = prev;
    }
}
