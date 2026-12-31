using BeamScribe.Core.Geometry;

namespace BeamScribe.Core.Editing;

public readonly record struct SelectionSummary(Rect2D Bounds, bool HasUnlockedShape, int MatchedCount);
