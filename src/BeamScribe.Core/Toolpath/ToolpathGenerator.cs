using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Toolpath;

public sealed class ToolpathGenerator : IToolpathGenerator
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

        var byLayer = CollectVisiblePolylinesByLayer(document, tol, cancellationToken);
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
                EmitFillLayer(job, layer, layerPolys, profile, passes, ref headPos, cancellationToken);
            }
            else
            {
                EmitLineOrDashedLayer(job, layer, layerPolys, passes, feed, powerS, travelSpeed, ref headPos, cancellationToken);
            }
        }

        ToolpathJobStatistics.PopulateStatisticsAndWarnings(job, document, profile, travelSpeed, cancellationToken);
        return job;
    }

    internal static TimeSpan EstimateDurationFromMinutes(double totalMinutes, out bool wasClamped) =>
        ToolpathJobStatistics.EstimateDurationFromMinutes(totalMinutes, out wasClamped);

    private static Dictionary<Guid, List<Polyline2D>> CollectVisiblePolylinesByLayer(
        LaserDocument document,
        double toleranceMm,
        CancellationToken cancellationToken)
    {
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
                    list = [];
                    byLayer[leaf.LayerId] = list;
                }
                list.AddRange(leaf.GetCachedWorldPolylines(worldTransform, toleranceMm));
            }
        }
        return byLayer;
    }

    private void EmitFillLayer(
        ToolpathJob job,
        LaserLayer layer,
        List<Polyline2D> layerPolys,
        MachineProfile profile,
        int passes,
        ref Point2D headPos,
        CancellationToken cancellationToken)
    {
        var closed = layerPolys.Where(p => p.IsClosed && p.Points.Count >= 3).ToList();
        int openSkipped = layerPolys.Count(p => !p.IsClosed);
        if (openSkipped > 0)
        {
            job.Warnings.Add($"Layer '{layer.Name}' (Fill) skipped {openSkipped} open path(s); Fill requires closed shapes.");
        }
        if (closed.Count == 0) return;

        var hatchPlan = HatchFillGenerator.PrepareHatchPlan(
            closed,
            layer,
            profile,
            _limits,
            existingMoveCount: job.Moves.Count,
            moveBudget: _limits.MaxTotalMovesPerJob,
            passes: passes,
            cancellationToken: cancellationToken);
        if (hatchPlan.IsEmpty) return;

        for (int pass = 0; pass < passes; pass++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            hatchPlan.EmitMovesInto(job.Moves, ref headPos, _limits, _limits.MaxTotalMovesPerJob, cancellationToken);
        }
    }

    private void EmitLineOrDashedLayer(
        ToolpathJob job,
        LaserLayer layer,
        List<Polyline2D> layerPolys,
        int passes,
        double feed,
        int powerS,
        double travelSpeed,
        ref Point2D headPos,
        CancellationToken cancellationToken)
    {
        var closed = layerPolys.Where(p => p.IsClosed && p.Points.Count >= 3).ToList();
        var open = layerPolys.Where(p => !p.IsClosed && p.Points.Count >= 2).ToList();

        if (closed.Count > 0 && Math.Abs(layer.KerfOffsetMm) > 1e-5)
        {
            var offsetPaths = Clipper2Helper.ApplyKerfOffset(Clipper2Helper.ToPaths64(closed), layer.KerfOffsetMm);
            closed = Clipper2Helper.ToPolylines2D(offsetPaths, isClosed: true);
        }

        bool isDashed = layer.Mode == LaserOperationMode.Dashed;
        PolylineMoveEmitter.ValidateOpenPolylinesMoveLowerBound(open, job.Moves.Count, passes, isDashed, _limits, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        var optimized = PathOptimizer.OptimizeLineOrder(
            closed,
            open,
            headPos,
            _limits.MaxExactNearestNeighborPolylines,
            cancellationToken);

        List<Polyline2D> toEmit = optimized;
        if (isDashed)
        {
            var dashedPolys = new List<Polyline2D>();
            foreach (var poly in optimized)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var dashes = DashedPathGenerator.SplitIntoDashes(poly, layer.DashLengthMm, layer.DashGapMm, _limits);
                _limits.ValidateMoveCount((long)job.Moves.Count + (long)(dashedPolys.Count + dashes.Count) * passes);
                dashedPolys.AddRange(dashes);
            }
            toEmit = dashedPolys;
        }

        for (int pass = 0; pass < passes; pass++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var poly in toEmit)
            {
                cancellationToken.ThrowIfCancellationRequested();
                PolylineMoveEmitter.EmitPolylineMoves(job, poly, ref headPos, feed, powerS, travelSpeed, layer.Id, _limits);
            }
        }
    }
}
