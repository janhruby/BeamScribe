using BeamScribe.Core.Geometry;

namespace BeamScribe.Core.Toolpath;

internal sealed class PreparedHatchPlan(
    IReadOnlyList<HatchSegment> segments,
    Guid layerId,
    double feed,
    int powerS,
    bool hasOverscan,
    double travelSpeedEstimateMmPerMin)
{
    public static PreparedHatchPlan Empty { get; } = new(
        [],
        Guid.Empty,
        1.0,
        0,
        false,
        1.0);

    public bool IsEmpty => segments.Count == 0;

    public List<ToolpathMove> EmitMoves(
        ref Point2D headPos,
        ToolpathLimits limits,
        int moveBudget,
        CancellationToken cancellationToken = default)
    {
        int movesPerSegment = hasOverscan ? 4 : 2;
        int initialCapacity = segments.Count == 0
            ? 0
            : (int)Math.Min(Math.Max(0, moveBudget), (long)segments.Count * movesPerSegment);
        var moves = new List<ToolpathMove>(initialCapacity);
        EmitMovesInto(moves, ref headPos, limits, moveBudget, cancellationToken);
        return moves;
    }

    public void EmitMovesInto(
        List<ToolpathMove> moves,
        ref Point2D headPos,
        ToolpathLimits limits,
        int moveBudget,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(moves);
        ArgumentNullException.ThrowIfNull(limits);
        cancellationToken.ThrowIfCancellationRequested();
        limits.ValidatePoint(headPos);

        if (segments.Count == 0) return;

        for (int i = 0; i < segments.Count; i++)
        {
            if ((i & 63) == 0) cancellationToken.ThrowIfCancellationRequested();

            var seg = segments[i];
            if (headPos.DistanceTo(seg.WorldLeadStart) > 1e-4)
            {
                AddMove(moves, new ToolpathMove(headPos, seg.WorldLeadStart, IsTravel: true, IsOverscan: false, travelSpeedEstimateMmPerMin, 0, layerId), limits, moveBudget);
            }

            if (hasOverscan)
            {
                AddMove(moves, new ToolpathMove(seg.WorldLeadStart, seg.WorldBurnStart, IsTravel: false, IsOverscan: true, feed, 0, layerId), limits, moveBudget);
            }

            AddMove(moves, new ToolpathMove(seg.WorldBurnStart, seg.WorldBurnEnd, IsTravel: false, IsOverscan: false, feed, powerS, layerId), limits, moveBudget);

            if (hasOverscan)
            {
                AddMove(moves, new ToolpathMove(seg.WorldBurnEnd, seg.WorldLeadEnd, IsTravel: false, IsOverscan: true, feed, 0, layerId), limits, moveBudget);
            }

            headPos = seg.WorldLeadEnd;
        }
    }

    private static void AddMove(List<ToolpathMove> moves, ToolpathMove move, ToolpathLimits limits, int moveBudget)
    {
        limits.ValidateMoveCount(moves.Count + 1L, moveBudget);
        moves.Add(move);
    }
}
