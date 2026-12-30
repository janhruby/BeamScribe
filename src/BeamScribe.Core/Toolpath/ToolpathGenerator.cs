using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Toolpath;

public sealed class ToolpathGenerator
{
    private readonly ToolpathLimits _limits;

    public ToolpathGenerator(ToolpathLimits? limits = null)
    {
        _limits = limits ?? ToolpathLimits.Default;
    }

    public ToolpathJob Generate(LaserDocument document, MachineProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(profile);
        cancellationToken.ThrowIfCancellationRequested();

        _limits.ValidateFinite(profile.CurveToleranceMm, nameof(profile.CurveToleranceMm));
        _limits.ValidateFinite(profile.TravelSpeedEstimateMmPerMin, nameof(profile.TravelSpeedEstimateMmPerMin));

        var job = new ToolpathJob();
        double tol = MachineProfileLimits.ClampCurveToleranceMm(profile.CurveToleranceMm);
        int maxS = MachineProfileLimits.ClampMaxSValue(profile.MaxSValue);
        double travelSpeed = MachineProfileLimits.ClampTravelSpeedMmPerMin(profile.TravelSpeedEstimateMmPerMin);

        // Group visible leaf shapes by LayerId
        var byLayer = new Dictionary<Guid, List<Polyline2D>>();
        foreach (var shape in document.Shapes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!shape.IsVisible) continue;
            foreach (var (leaf, worldTransform) in shape.EnumerateLeafShapesWithTransform())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!leaf.IsVisible) continue;
                if (!byLayer.TryGetValue(leaf.LayerId, out var list))
                {
                    list = new List<Polyline2D>();
                    byLayer[leaf.LayerId] = list;
                }
                list.AddRange(leaf.GetCachedWorldPolylines(worldTransform, tol));
            }
        }

        var headPos = Point2D.Zero;
        var orderedLayers = document.Layers
            .Where(l => l.IsVisible && l.IsOutputEnabled)
            .OrderBy(l => l.Order)
            .ToList();

        foreach (var layer in orderedLayers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!byLayer.TryGetValue(layer.Id, out var layerPolys) || layerPolys.Count == 0)
                continue;

            _limits.ValidateLayerForToolpath(layer);
            _limits.ValidatePolylines(layerPolys, cancellationToken);

            int passes = Math.Max(ToolpathLimits.MinPasses, layer.Passes);
            int powerS = Math.Clamp((int)Math.Round(Math.Clamp(layer.PowerPercent, 0, 100) / 100.0 * maxS), 0, maxS);
            double feed = ToolpathLimits.ClampSpeedMmPerMin(layer.SpeedMmPerMin);
            job.LayerAirAssistModes[layer.Id] = Enum.IsDefined(layer.AirAssistMode)
                ? layer.AirAssistMode
                : AirAssistMode.Off;

            if (layer.Mode == LaserOperationMode.Fill)
            {
                var closed = layerPolys.Where(p => p.IsClosed && p.Points.Count >= 3).ToList();
                int openSkipped = layerPolys.Count(p => !p.IsClosed);
                if (openSkipped > 0)
                {
                    job.Warnings.Add($"Layer '{layer.Name}' (Fill) skipped {openSkipped} open path(s); Fill requires closed shapes.");
                }
                if (closed.Count == 0) continue;

                var hatchPlan = HatchFillGenerator.PrepareHatchPlan(
                    closed,
                    layer,
                    profile,
                    _limits,
                    existingMoveCount: job.Moves.Count,
                    moveBudget: _limits.MaxTotalMovesPerJob,
                    passes: passes,
                    cancellationToken: cancellationToken);
                if (hatchPlan.IsEmpty) continue;

                for (int pass = 0; pass < passes; pass++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    hatchPlan.EmitMovesInto(job.Moves, ref headPos, _limits, _limits.MaxTotalMovesPerJob, cancellationToken);
                }
            }
            else
            {
                var closed = layerPolys.Where(p => p.IsClosed && p.Points.Count >= 3).ToList();
                var open = layerPolys.Where(p => !p.IsClosed && p.Points.Count >= 2).ToList();

                if (closed.Count > 0 && Math.Abs(layer.KerfOffsetMm) > 1e-5)
                {
                    var offsetPaths = Clipper2Helper.ApplyKerfOffset(
                        Clipper2Helper.ToPaths64(closed),
                        layer.KerfOffsetMm);
                    closed = Clipper2Helper.ToPolylines2D(offsetPaths, isClosed: true);
                }

                if (layer.Mode == LaserOperationMode.Dashed)
                {
                    ValidateOpenPolylinesMoveLowerBound(open, job.Moves.Count, passes, isDashed: true, _limits, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    var optimized = PathOptimizer.OptimizeLineOrder(
                        closed,
                        open,
                        headPos,
                        _limits.MaxExactNearestNeighborPolylines,
                        cancellationToken);
                    var dashedPolys = new List<Polyline2D>();
                    foreach (var poly in optimized)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var dashes = DashedPathGenerator.SplitIntoDashes(poly, layer.DashLengthMm, layer.DashGapMm, _limits);
                        _limits.ValidateMoveCount((long)job.Moves.Count + (long)(dashedPolys.Count + dashes.Count) * passes);
                        dashedPolys.AddRange(dashes);
                    }

                    for (int pass = 0; pass < passes; pass++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        foreach (var dash in dashedPolys)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            EmitPolylineMoves(job, dash, ref headPos, feed, powerS, travelSpeed, layer.Id, _limits);
                        }
                    }
                }
                else
                {
                    ValidateOpenPolylinesMoveLowerBound(open, job.Moves.Count, passes, isDashed: false, _limits, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    var optimized = PathOptimizer.OptimizeLineOrder(
                        closed,
                        open,
                        headPos,
                        _limits.MaxExactNearestNeighborPolylines,
                        cancellationToken);
                    for (int pass = 0; pass < passes; pass++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        foreach (var poly in optimized)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            EmitPolylineMoves(job, poly, ref headPos, feed, powerS, travelSpeed, layer.Id, _limits);
                        }
                    }
                }
            }
        }

        // Compute bounds (excluding initial travel from (0,0)) and statistics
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
                bounds = bounds.Union(Rect2D.FromPoints(new[] { m.Start, m.End }));
            }

            if (m.IsTravel)
            {
                travelDist += len;
                totalMinutes += len / travelSpeed;
            }
            else
            {
                cutDist += len;
                totalMinutes += len / Math.Max(1.0, m.FeedRate);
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

        return job;
    }

    internal static TimeSpan EstimateDurationFromMinutes(double totalMinutes, out bool wasClamped)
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

    private static void ValidateOpenPolylinesMoveLowerBound(
        List<Polyline2D> openPolylines,
        int existingMoveCount,
        int passes,
        bool isDashed,
        ToolpathLimits limits,
        CancellationToken cancellationToken)
    {
        if (openPolylines.Count == 0)
        {
            return;
        }

        long minBurnMovesPerPass = 0;
        for (int i = 0; i < openPolylines.Count; i++)
        {
            if ((i & 1023) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            var pts = openPolylines[i].Points;
            if (pts.Count < 2)
            {
                continue;
            }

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

    private static void EmitPolylineMoves(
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
