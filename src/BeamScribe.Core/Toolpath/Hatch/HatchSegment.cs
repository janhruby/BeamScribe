using BeamScribe.Core.Geometry;

namespace BeamScribe.Core.Toolpath;

internal readonly record struct HatchSegment(
    Point2D WorldLeadStart,
    Point2D WorldBurnStart,
    Point2D WorldBurnEnd,
    Point2D WorldLeadEnd);
