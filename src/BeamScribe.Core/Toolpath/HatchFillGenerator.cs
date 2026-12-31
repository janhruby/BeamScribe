using System.Runtime.CompilerServices;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Toolpath;

public static class HatchFillGenerator
{
    public static List<ToolpathMove> GenerateHatchMoves(
        IEnumerable<Polyline2D> closedPolylines,
        LaserLayer layer,
        MachineProfile profile,
        ref Point2D headPos,
        ToolpathLimits? limits = null,
        int? maxMoves = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(closedPolylines);
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(profile);
        cancellationToken.ThrowIfCancellationRequested();

        var activeLimits = limits ?? ToolpathLimits.Default;
        int moveBudget = maxMoves ?? activeLimits.MaxTotalMovesPerJob;

        activeLimits.ValidateLayerForToolpath(layer);
        activeLimits.ValidateFinite(profile.TravelSpeedEstimateMmPerMin, nameof(profile.TravelSpeedEstimateMmPerMin));
        activeLimits.ValidatePoint(headPos);

        var plan = PrepareHatchPlan(
            closedPolylines,
            layer,
            profile,
            activeLimits,
            existingMoveCount: 0,
            moveBudget: moveBudget,
            passes: ToolpathLimits.MinPasses,
            cancellationToken: cancellationToken);
        return plan.EmitMoves(ref headPos, activeLimits, moveBudget, cancellationToken);
    }

    // Keep non-inlined: ToolpathLimitsTests asserts PrepareHatchPlan appears on limit-exceeded stack traces.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static PreparedHatchPlan PrepareHatchPlan(
        IEnumerable<Polyline2D> closedPolylines,
        LaserLayer layer,
        MachineProfile profile,
        ToolpathLimits? limits = null,
        int existingMoveCount = 0,
        int? moveBudget = null,
        int passes = ToolpathLimits.MinPasses,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(closedPolylines);
        ArgumentNullException.ThrowIfNull(layer);
        ArgumentNullException.ThrowIfNull(profile);
        cancellationToken.ThrowIfCancellationRequested();

        var activeLimits = limits ?? ToolpathLimits.Default;
        int effectiveMoveBudget = moveBudget ?? activeLimits.MaxTotalMovesPerJob;
        int effectivePasses = Math.Max(ToolpathLimits.MinPasses, passes);
        int effectiveExistingMoves = Math.Max(0, existingMoveCount);

        activeLimits.ValidateLayerForToolpath(layer);
        activeLimits.ValidateFinite(profile.TravelSpeedEstimateMmPerMin, nameof(profile.TravelSpeedEstimateMmPerMin));

        var closedList = closedPolylines.Where(p => p.IsClosed && p.Points.Count >= 3).ToList();
        if (closedList.Count == 0) return PreparedHatchPlan.Empty;

        activeLimits.ValidatePolylines(closedList, cancellationToken);

        var normalized = Clipper2Helper.NormalizeClosedPolygons(closedList);
        if (Math.Abs(layer.KerfOffsetMm) > 1e-5)
        {
            normalized = Clipper2Helper.ApplyKerfOffsetNormalized(normalized, layer.KerfOffsetMm);
        }

        if (normalized.Count == 0) return PreparedHatchPlan.Empty;

        double angleDeg = layer.HatchAngleDeg;
        var toLocal = Matrix2D.CreateRotationDegrees(-angleDeg);
        var toWorld = Matrix2D.CreateRotationDegrees(angleDeg);

        if (!ScanlineSweepBuilder.TryComputeLocalBounds(
                normalized, toLocal,
                out double minXBound, out double minYBound,
                out double maxXBound, out double maxYBound,
                out int totalVertices))
        {
            return PreparedHatchPlan.Empty;
        }

        double interval = Math.Max(ToolpathLimits.MinHatchIntervalMm, layer.HatchIntervalMm);
        double minX = minXBound - 1.0;
        double maxX = maxXBound + 1.0;
        double startY = minYBound + interval * 0.5;
        double endY = maxYBound;

        activeLimits.ValidateScaledClipperCoordinate(minX, "X");
        activeLimits.ValidateScaledClipperCoordinate(maxX, "X");
        activeLimits.ValidateScaledClipperCoordinate(startY, "Y");
        activeLimits.ValidateScaledClipperCoordinate(endY, "Y");

        if (startY > endY) return PreparedHatchPlan.Empty;

        double rawScanlineCount = Math.Floor((endY - startY) / interval) + 1.0;
        activeLimits.ValidateScanlineCount(rawScanlineCount, layer.Name);
        int scanlineCount = (int)rawScanlineCount;

        cancellationToken.ThrowIfCancellationRequested();

        double overscan = Math.Max(ToolpathLimits.MinOverscanMm, layer.OverscanMm);
        bool hasOverscan = overscan > 1e-4;
        var preparedSegments = ScanlineSweepBuilder.Sweep(
            normalized,
            toLocal,
            toWorld,
            totalVertices,
            startY,
            endY,
            interval,
            scanlineCount,
            overscan,
            hasOverscan,
            activeLimits,
            effectiveExistingMoves,
            effectiveMoveBudget,
            effectivePasses,
            cancellationToken);

        if (preparedSegments.Count == 0) return PreparedHatchPlan.Empty;

        int maxS = MachineProfileLimits.ClampMaxSValue(profile.MaxSValue);
        int powerS = Math.Clamp((int)Math.Round(Math.Clamp(layer.PowerPercent, 0, 100) / 100.0 * maxS), 0, maxS);
        double feed = ToolpathLimits.ClampSpeedMmPerMin(layer.SpeedMmPerMin);
        double travelSpeed = MachineProfileLimits.ClampTravelSpeedMmPerMin(profile.TravelSpeedEstimateMmPerMin);

        return new PreparedHatchPlan(preparedSegments, layer.Id, feed, powerS, hasOverscan, travelSpeed);
    }
}
