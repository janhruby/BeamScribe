using System.Globalization;
using System.Windows;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using SkiaSharp;

namespace BeamScribe.App.Controls;

internal static class CanvasBedAndRulerRenderer
{
    public const int MaxGridLinesPerAxis = 2_000;

    public static int DrawWorkBed(
        SKCanvas canvas,
        CanvasViewport viewport,
        float viewW,
        float viewH,
        MachineProfile machine,
        CanvasPaintResources paints)
    {
        int drawnGridLines = 0;

        double workW = MachineProfileLimits.ClampWorkAreaMm(machine.WorkAreaWidthMm);
        double workH = MachineProfileLimits.ClampWorkAreaMm(machine.WorkAreaHeightMm);

        var bl = viewport.WorldToScreen(new Point2D(0, 0));
        var tr = viewport.WorldToScreen(new Point2D(workW, workH));
        var bedRect = new SKRect(bl.X, tr.Y, tr.X, bl.Y);

        canvas.DrawRect(bedRect, paints.BedFill);

        if (viewport.ShowGrid &&
            double.IsFinite(viewport.GridSpacingMm) &&
            viewport.GridSpacingMm > 0 &&
            double.IsFinite(viewport.Zoom) &&
            viewport.Zoom > 0)
        {
            var visibleWorldBounds = ComputeVisibleWorldBounds(viewport, viewW, viewH);
            if (!visibleWorldBounds.IsEmpty)
            {
                double step = Math.Max(0.001, viewport.GridSpacingMm);
                double minStep = 8.0 / viewport.Zoom;
                if (step < minStep)
                {
                    double pow = Math.Ceiling(Math.Log2(minStep / step));
                    step *= Math.Pow(2.0, pow);
                }

                if (double.IsFinite(step) && step > 0)
                {
                    drawnGridLines += DrawVerticalGridLines(canvas, viewport, bedRect, visibleWorldBounds, workW, step, paints);
                    drawnGridLines += DrawHorizontalGridLines(canvas, viewport, bedRect, visibleWorldBounds, workH, step, paints);
                }
            }
        }

        canvas.DrawRect(bedRect, paints.BedBorder);

        float axisLen = (float)Math.Min(25.0 * viewport.Zoom, 45.0);
        canvas.DrawLine(bl.X, bl.Y, bl.X + axisLen, bl.Y, paints.XAxis);
        canvas.DrawLine(bl.X, bl.Y, bl.X, bl.Y - axisLen, paints.YAxis);

        return drawnGridLines;
    }

    public static void DrawRulers(
        SKCanvas canvas,
        float viewW,
        float viewH,
        CanvasViewport viewport,
        CanvasPaintResources paints)
    {
        float ruler = CanvasViewport.RulerPx;
        canvas.DrawRect(new SKRect(0, 0, viewW, ruler), paints.RulerBg);
        canvas.DrawRect(new SKRect(0, 0, ruler, viewH), paints.RulerBg);
        canvas.DrawLine(ruler, ruler, viewW, ruler, paints.RulerLine);
        canvas.DrawLine(ruler, ruler, ruler, viewH, paints.RulerLine);

        double stepMm = viewport.PickRulerStepMm();
        double minWorldX = viewport.ScreenToWorld(new Point(ruler, 0)).X;
        double maxWorldX = viewport.ScreenToWorld(new Point(viewW, 0)).X;
        double startX = Math.Floor(minWorldX / stepMm) * stepMm;

        for (double x = startX; x <= maxWorldX; x += stepMm)
        {
            float sx = viewport.WorldToScreen(new Point2D(x, 0)).X;
            if (sx < ruler) continue;
            canvas.DrawLine(sx, ruler - 6, sx, ruler, paints.RulerLine);
            canvas.DrawText(x.ToString("0", CultureInfo.InvariantCulture), sx + 2, ruler - 8, SKTextAlign.Left, paints.RulerFont, paints.RulerText);
        }

        double minWorldY = viewport.ScreenToWorld(new Point(0, viewH)).Y;
        double maxWorldY = viewport.ScreenToWorld(new Point(0, ruler)).Y;
        double startY = Math.Floor(minWorldY / stepMm) * stepMm;

        for (double y = startY; y <= maxWorldY; y += stepMm)
        {
            float sy = viewport.WorldToScreen(new Point2D(0, y)).Y;
            if (sy < ruler) continue;
            canvas.DrawLine(ruler - 6, sy, ruler, sy, paints.RulerLine);
            canvas.Save();
            canvas.Translate(ruler - 8, sy - 2);
            canvas.RotateDegrees(-90);
            canvas.DrawText(y.ToString("0", CultureInfo.InvariantCulture), 0, 0, SKTextAlign.Left, paints.RulerFont, paints.RulerText);
            canvas.Restore();
        }
    }

    public static Rect2D ComputeVisibleWorldBounds(CanvasViewport viewport, float viewW, float viewH)
    {
        if (viewW <= CanvasViewport.RulerPx || viewH <= CanvasViewport.RulerPx)
            return Rect2D.Empty;

        var bl = viewport.ScreenToWorld(new Point(CanvasViewport.RulerPx, viewH));
        var tr = viewport.ScreenToWorld(new Point(viewW, CanvasViewport.RulerPx));
        double marginMm = Math.Max(1.0, 4.0 / Math.Max(viewport.Zoom, 1e-6));
        return Rect2D.FromMinMax(
            Math.Min(bl.X, tr.X),
            Math.Min(bl.Y, tr.Y),
            Math.Max(bl.X, tr.X),
            Math.Max(bl.Y, tr.Y)).Inflate(marginMm);
    }

    private static int DrawVerticalGridLines(
        SKCanvas canvas,
        CanvasViewport viewport,
        SKRect bedRect,
        Rect2D visibleWorldBounds,
        double workW,
        double step,
        CanvasPaintResources paints)
    {
        double minX = Math.Max(0.0, visibleWorldBounds.MinX);
        double maxX = Math.Min(workW, visibleWorldBounds.MaxX);
        if (minX > maxX) return 0;

        long startIdx = Math.Max(0L, (long)Math.Floor(minX / step));
        long maxWorkIdx = (long)Math.Floor((workW + 1e-4) / step);
        long endIdx = Math.Min(maxWorkIdx, (long)Math.Ceiling(maxX / step));
        int drawnX = 0;
        for (long idx = startIdx; idx <= endIdx && drawnX < MaxGridLinesPerAxis; idx++, drawnX++)
        {
            double x = idx * step;
            if (x > workW + 1e-4) break;
            float sx = viewport.WorldToScreen(new Point2D(x, 0)).X;
            canvas.DrawLine(sx, bedRect.Top, sx, bedRect.Bottom, (idx % 5 == 0) ? paints.MajorGrid : paints.MinorGrid);
        }
        return drawnX;
    }

    private static int DrawHorizontalGridLines(
        SKCanvas canvas,
        CanvasViewport viewport,
        SKRect bedRect,
        Rect2D visibleWorldBounds,
        double workH,
        double step,
        CanvasPaintResources paints)
    {
        double minY = Math.Max(0.0, visibleWorldBounds.MinY);
        double maxY = Math.Min(workH, visibleWorldBounds.MaxY);
        if (minY > maxY) return 0;

        long startIdx = Math.Max(0L, (long)Math.Floor(minY / step));
        long maxWorkIdx = (long)Math.Floor((workH + 1e-4) / step);
        long endIdx = Math.Min(maxWorkIdx, (long)Math.Ceiling(maxY / step));
        int drawnY = 0;
        for (long idx = startIdx; idx <= endIdx && drawnY < MaxGridLinesPerAxis; idx++, drawnY++)
        {
            double y = idx * step;
            if (y > workH + 1e-4) break;
            float sy = viewport.WorldToScreen(new Point2D(0, y)).Y;
            canvas.DrawLine(bedRect.Left, sy, bedRect.Right, sy, (idx % 5 == 0) ? paints.MajorGrid : paints.MinorGrid);
        }
        return drawnY;
    }
}
