using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Toolpath;

public static class HatchFillGenerator
{
    public static List<ToolpathMove> GenerateHatchMoves(
        IEnumerable<Polyline2D> closedPolylines,
        LaserLayer layer,
        MachineProfile profile,
        ref Point2D headPos)
    {
        var moves = new List<ToolpathMove>();
        var closedList = closedPolylines.Where(p => p.IsClosed && p.Points.Count >= 3).ToList();
        if (closedList.Count == 0) return moves;

        var normalized = Clipper2Helper.NormalizeClosedPolygons(closedList);
        if (Math.Abs(layer.KerfOffsetMm) > 1e-5)
        {
            normalized = Clipper2Helper.ApplyKerfOffset(normalized, layer.KerfOffsetMm);
        }

        if (normalized.Count == 0) return moves;

        var polys = Clipper2Helper.ToPolylines2D(normalized, isClosed: true);
        if (polys.Count == 0) return moves;

        double angleDeg = layer.HatchAngleDeg;
        var toLocal = Matrix2D.CreateRotationDegrees(-angleDeg);
        var toWorld = Matrix2D.CreateRotationDegrees(angleDeg);

        var rotatedPolys = polys.Select(p => p.Transform(toLocal)).ToList();
        var rotatedBounds = Rect2D.Empty;
        foreach (var rp in rotatedPolys)
        {
            rotatedBounds = rotatedBounds.Union(rp.GetBounds());
        }
        if (rotatedBounds.IsEmpty) return moves;

        double interval = Math.Max(0.02, layer.HatchIntervalMm);
        double minX = rotatedBounds.MinX - 1.0;
        double maxX = rotatedBounds.MaxX + 1.0;
        double startY = rotatedBounds.MinY + interval * 0.5;
        double endY = rotatedBounds.MaxY;

        var scanlines = new Paths64();
        var rowYs = new List<double>();
        for (double y = startY; y <= endY; y += interval)
        {
            long iy = (long)Math.Round(y * Clipper2Helper.Scale);
            scanlines.Add(new Path64
            {
                new Point64((long)Math.Round(minX * Clipper2Helper.Scale), iy),
                new Point64((long)Math.Round(maxX * Clipper2Helper.Scale), iy)
            });
            rowYs.Add(y);
        }

        if (scanlines.Count == 0) return moves;

        var clipped = Clipper2Helper.ClipOpenScanlines(Clipper2Helper.ToPaths64(rotatedPolys), scanlines);
        if (clipped.Count == 0) return moves;

        // Group clipped horizontal segments by quantized Y row
        var rows = new SortedDictionary<long, List<(double X1, double X2)>>();
        foreach (var seg in clipped)
        {
            if (seg.Count < 2) continue;
            long yKey = seg[0].Y;
            double x1 = seg[0].X / Clipper2Helper.Scale;
            double x2 = seg[^1].X / Clipper2Helper.Scale;
            if (Math.Abs(x2 - x1) < 1e-4) continue;
            double left = Math.Min(x1, x2);
            double right = Math.Max(x1, x2);

            if (!rows.TryGetValue(yKey, out var list))
            {
                list = new List<(double, double)>();
                rows[yKey] = list;
            }
            list.Add((left, right));
        }

        int powerS = (int)Math.Round(Math.Clamp(layer.PowerPercent, 0, 100) / 100.0 * profile.MaxSValue);
        double feed = Math.Max(1.0, layer.SpeedMmPerMin);
        double overscan = Math.Max(0.0, layer.OverscanMm);

        bool leftToRight = true;
        foreach (var (yKey, segments) in rows)
        {
            double yLocal = yKey / Clipper2Helper.Scale;
            segments.Sort((a, b) => a.X1.CompareTo(b.X1));
            if (!leftToRight)
            {
                segments.Reverse();
            }

            foreach (var (segLeft, segRight) in segments)
            {
                var localBurnStart = leftToRight ? new Point2D(segLeft, yLocal) : new Point2D(segRight, yLocal);
                var localBurnEnd = leftToRight ? new Point2D(segRight, yLocal) : new Point2D(segLeft, yLocal);

                double dir = leftToRight ? 1.0 : -1.0;
                var localLeadStart = overscan > 1e-4
                    ? new Point2D(localBurnStart.X - dir * overscan, yLocal)
                    : localBurnStart;
                var localLeadEnd = overscan > 1e-4
                    ? new Point2D(localBurnEnd.X + dir * overscan, yLocal)
                    : localBurnEnd;

                var worldLeadStart = toWorld.TransformPoint(localLeadStart);
                var worldBurnStart = toWorld.TransformPoint(localBurnStart);
                var worldBurnEnd = toWorld.TransformPoint(localBurnEnd);
                var worldLeadEnd = toWorld.TransformPoint(localLeadEnd);

                if (headPos.DistanceTo(worldLeadStart) > 1e-4)
                {
                    moves.Add(new ToolpathMove(headPos, worldLeadStart, IsTravel: true, IsOverscan: false, profile.TravelSpeedEstimateMmPerMin, 0, layer.Id));
                }

                if (overscan > 1e-4)
                {
                    moves.Add(new ToolpathMove(worldLeadStart, worldBurnStart, IsTravel: false, IsOverscan: true, feed, 0, layer.Id));
                }

                moves.Add(new ToolpathMove(worldBurnStart, worldBurnEnd, IsTravel: false, IsOverscan: false, feed, powerS, layer.Id));

                if (overscan > 1e-4)
                {
                    moves.Add(new ToolpathMove(worldBurnEnd, worldLeadEnd, IsTravel: false, IsOverscan: true, feed, 0, layer.Id));
                }

                headPos = worldLeadEnd;
            }

            leftToRight = !leftToRight;
        }

        return moves;
    }
}
