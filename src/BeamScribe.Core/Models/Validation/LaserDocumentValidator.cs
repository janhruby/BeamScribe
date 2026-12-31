using BeamScribe.Core.Toolpath;

namespace BeamScribe.Core.Models;

internal static class LaserDocumentValidator
{
    public const int MaxShapeNestingDepth = 64;

    public static void ValidateAndNormalizeLayers(List<LaserLayer> layers)
    {
        var limits = ToolpathLimits.Default;
        foreach (var layer in layers)
        {
            if (layer == null)
            {
                throw new InvalidDataException("Project contains a null layer entry.");
            }

            try
            {
                limits.ValidateLayerForToolpath(layer);
            }
            catch (ToolpathLimitExceededException ex)
            {
                throw new InvalidDataException(ex.Message, ex);
            }

            layer.SpeedMmPerMin = Math.Max(ToolpathLimits.MinSpeedMmPerMin, layer.SpeedMmPerMin);
            layer.Passes = Math.Max(ToolpathLimits.MinPasses, layer.Passes);
            layer.HatchIntervalMm = Math.Max(ToolpathLimits.MinHatchIntervalMm, layer.HatchIntervalMm);
            layer.DashLengthMm = Math.Max(ToolpathLimits.MinDashLengthMm, layer.DashLengthMm);
            layer.DashGapMm = Math.Max(ToolpathLimits.MinDashGapMm, layer.DashGapMm);
            layer.OverscanMm = Math.Max(ToolpathLimits.MinOverscanMm, layer.OverscanMm);
        }
    }

    public static void ValidateShapes(List<ShapeItem> shapes, int depth = 0)
    {
        if (depth > MaxShapeNestingDepth)
        {
            throw new InvalidDataException($"Project exceeds maximum shape group nesting depth of {MaxShapeNestingDepth}.");
        }

        var limits = ToolpathLimits.Default;
        foreach (var shape in shapes)
        {
            if (shape == null)
            {
                throw new InvalidDataException("Project contains a null shape entry.");
            }

            switch (shape)
            {
                case TextShape textShape:
                    try
                    {
                        limits.ValidateTextShape(textShape);
                    }
                    catch (ToolpathLimitExceededException ex)
                    {
                        throw new InvalidDataException(ex.Message, ex);
                    }
                    break;

                case GroupShape group:
                    if (group.Children == null)
                    {
                        throw new InvalidDataException("Group shape contains a null Children collection.");
                    }
                    ValidateShapes(group.Children, depth + 1);
                    break;

                case PathShape path:
                    if (path.SubPaths == null)
                    {
                        throw new InvalidDataException("Path shape contains a null SubPaths collection.");
                    }
                    foreach (var subPath in path.SubPaths)
                    {
                        if (subPath == null)
                        {
                            throw new InvalidDataException("Path shape contains a null sub-path entry.");
                        }
                        if (subPath.Points == null)
                        {
                            throw new InvalidDataException("Path sub-path contains a null Points collection.");
                        }
                    }
                    break;
            }
        }
    }
}
