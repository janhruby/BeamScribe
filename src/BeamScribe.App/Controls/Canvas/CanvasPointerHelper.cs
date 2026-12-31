using System.Windows;
using BeamScribe.App.ViewModels;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Controls;

internal static class CanvasPointerHelper
{
    public static CanvasCursorKind ResolveHoverCursor(
        CanvasViewport viewport,
        DocumentHitTester hitTester,
        bool spacePanDown,
        Point px,
        Point2D world,
        CanvasTool activeTool,
        LaserDocument document,
        SelectionState selection)
    {
        if (spacePanDown || activeTool == CanvasTool.Pan) return CanvasCursorKind.SizeAll;
        if (activeTool is CanvasTool.Line or CanvasTool.Rectangle or CanvasTool.RoundedRectangle or CanvasTool.Ellipse or CanvasTool.Text)
            return CanvasCursorKind.Cross;

        var selectionSummary = selection.GetSelectionSummary(document);
        var selBounds = selectionSummary.Bounds;
        if (!selBounds.IsEmpty)
        {
            var rotHandlePx = CanvasRenderer.GetRotateHandleScreenPos(viewport, selBounds);
            if (Distance(px, rotHandlePx) <= 9.0) return CanvasCursorKind.SizeAll;

            int handleIdx = HitTestResizeHandle(viewport, px, selBounds);
            if (handleIdx >= 0) return GetResizeHandleCursor(handleIdx);
        }

        var hit = HitTestShape(viewport, hitTester, document, world);
        if (hit is { IsLocked: false }) return CanvasCursorKind.SizeAll;
        if (selectionSummary.HasUnlockedShape && !selBounds.IsEmpty && selBounds.Contains(world)) return CanvasCursorKind.SizeAll;
        return CanvasCursorKind.Arrow;
    }

    public static CanvasCursorKind ResolveIdleToolCursor(bool spacePanDown, CanvasTool activeTool) =>
        spacePanDown || activeTool == CanvasTool.Pan
            ? CanvasCursorKind.SizeAll
            : activeTool is CanvasTool.Line or CanvasTool.Rectangle or CanvasTool.RoundedRectangle or CanvasTool.Ellipse or CanvasTool.Text
                ? CanvasCursorKind.Cross
                : CanvasCursorKind.Arrow;

    public static ShapeItem? HitTestShape(CanvasViewport viewport, DocumentHitTester hitTester, LaserDocument document, Point2D world) =>
        hitTester.HitTestShape(document, world, Math.Max(1.5, 6.0 / viewport.Zoom));

    public static int HitTestResizeHandle(CanvasViewport viewport, Point px, Rect2D bounds)
    {
        Span<Point> handles = stackalloc Point[8];
        CanvasRenderer.WriteResizeHandleScreenPositions(viewport, bounds, handles);
        for (int i = 0; i < handles.Length; i++)
        {
            if (Distance(px, handles[i]) <= 8.0) return i;
        }
        return -1;
    }

    public static CanvasCursorKind GetResizeHandleCursor(int handleIndex) => handleIndex switch
    {
        0 or 7 => CanvasCursorKind.SizeNESW,
        2 or 5 => CanvasCursorKind.SizeNWSE,
        1 or 6 => CanvasCursorKind.SizeNS,
        3 or 4 => CanvasCursorKind.SizeWE,
        _ => CanvasCursorKind.Arrow
    };

    public static bool ExceedsDragThreshold(Point startPx, Point currentPx) =>
        Math.Abs(currentPx.X - startPx.X) >= SystemParameters.MinimumHorizontalDragDistance ||
        Math.Abs(currentPx.Y - startPx.Y) >= SystemParameters.MinimumVerticalDragDistance;

    public static double Distance(Point a, Point b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
