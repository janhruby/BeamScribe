using BeamScribe.Core.Geometry;

namespace BeamScribe.App.ViewModels;

public readonly record struct InteractiveTransformPreview(
    Rect2D Bounds,
    int SelectedCount,
    string? SingleShapeName,
    double? SingleRotationDegrees,
    double? SingleCornerRadius);
