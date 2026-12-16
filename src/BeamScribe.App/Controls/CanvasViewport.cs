using System;
using System.Windows;
using BeamScribe.Core.Geometry;
using SkiaSharp;

namespace BeamScribe.App.Controls;

public sealed class CanvasViewport
{
    public const float RulerPx = 24f;

    public double Zoom { get; private set; } = 1.5; // pixels per mm
    public double PanX { get; private set; } = 40;
    public double PanY { get; private set; } = 40;
    public bool ShowGrid { get; set; } = true;
    public bool SnapToGrid { get; set; } = true;
    public double GridSpacingMm { get; set; } = 10.0;

    public double ZoomPercent => Zoom * 100.0;

    public void ZoomToFit(double actualWidth, double actualHeight, double bedWidthMm, double bedHeightMm)
    {
        double w = Math.Max(100, actualWidth - RulerPx - 30);
        double h = Math.Max(100, actualHeight - RulerPx - 30);
        double bedW = Math.Max(10, bedWidthMm);
        double bedH = Math.Max(10, bedHeightMm);

        Zoom = Math.Clamp(Math.Min(w / bedW, h / bedH), 0.15, 40.0);
        PanX = RulerPx + (actualWidth - RulerPx - bedW * Zoom) * 0.5;
        double bedTopPx = RulerPx + (actualHeight - RulerPx - bedH * Zoom) * 0.5;
        PanY = bedTopPx + bedH * Zoom;
    }

    public void ZoomAtPoint(Point px, int wheelDelta)
    {
        var before = ScreenToWorld(px);
        double factor = wheelDelta > 0 ? 1.15 : 1.0 / 1.15;
        Zoom = Math.Clamp(Zoom * factor, 0.1, 80.0);
        PanX = px.X - before.X * Zoom;
        PanY = px.Y + before.Y * Zoom;
    }

    public void PanBy(double dxPx, double dyPx)
    {
        PanX += dxPx;
        PanY += dyPx;
    }

    public Point2D ScreenToWorld(Point px)
    {
        double wx = (px.X - PanX) / Zoom;
        double wy = (PanY - px.Y) / Zoom;
        return new Point2D(wx, wy);
    }

    public SKPoint WorldToScreen(Point2D w)
    {
        float sx = (float)(PanX + w.X * Zoom);
        float sy = (float)(PanY - w.Y * Zoom);
        return new SKPoint(sx, sy);
    }

    public Point2D SnapIfEnabled(Point2D p)
    {
        if (!SnapToGrid || GridSpacingMm <= 0) return p;
        return new Point2D(
            Math.Round(p.X / GridSpacingMm) * GridSpacingMm,
            Math.Round(p.Y / GridSpacingMm) * GridSpacingMm);
    }

    public double PickRulerStepMm()
    {
        double[] steps = { 1, 2, 5, 10, 20, 50, 100, 200, 500 };
        foreach (var s in steps)
        {
            if (s * Zoom >= 42.0) return s;
        }
        return 500;
    }
}
