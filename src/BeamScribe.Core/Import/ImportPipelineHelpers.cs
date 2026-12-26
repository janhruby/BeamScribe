using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Import;

internal static class ImportPipelineHelpers
{
    public static void ValidateFileSize(string filePath, long maxBytes, string fileFormat)
    {
        var fileInfo = new FileInfo(filePath);
        if (fileInfo.Length > maxBytes)
        {
            throw new InvalidDataException($"{fileFormat} file exceeds maximum supported size of {maxBytes / (1024 * 1024)} MB.");
        }
    }

    public static void AlignShapesToOrigin(IReadOnlyList<ShapeItem> shapes, ImportOptions options)
    {
        var totalBounds = Rect2D.Empty;
        foreach (var item in shapes)
        {
            totalBounds = totalBounds.Union(item.GetWorldBounds(options.CurveToleranceMm));
        }

        if (!totalBounds.IsEmpty)
        {
            double dx = options.PlaceAtOriginMm.X - totalBounds.MinX;
            double dy = options.PlaceAtOriginMm.Y - totalBounds.MinY;
            if (dx == 0 && dy == 0)
            {
                return;
            }

            var shift = Matrix2D.CreateTranslation(dx, dy);
            foreach (var item in shapes)
            {
                item.Transform = Matrix2D.Multiply(shift, item.Transform);
            }
        }
    }

    public static ImportResult CreateImportResult(
        string groupName,
        string defaultGroupName,
        LaserDocument document,
        List<ShapeItem> children,
        List<LaserLayer> createdLayers)
    {
        var group = new GroupShape
        {
            Name = string.IsNullOrWhiteSpace(groupName) ? defaultGroupName : groupName,
            LayerId = document.EnsureDefaultLayer().Id,
            Children = children
        };

        return new ImportResult
        {
            RootGroup = group,
            CreatedLayers = createdLayers
        };
    }

    public static ImportResult BuildParseErrorResult(
        string groupName,
        string defaultGroupName,
        string fileFormat,
        string issueCode,
        string issueTitle,
        string remediation,
        Exception ex,
        LaserDocument document)
    {
        var result = new ImportResult
        {
            RootGroup = new GroupShape
            {
                Name = string.IsNullOrWhiteSpace(groupName) ? defaultGroupName : groupName,
                LayerId = document.EnsureDefaultLayer().Id
            },
            Summary = new ImportSummary
            {
                FileFormat = fileFormat,
                DetectedUnits = "Unknown"
            }
        };

        result.AddIssue(new ImportIssue(
            ImportIssueSeverity.Error,
            issueCode,
            issueTitle,
            ex.Message,
            remediation));
        return result;
    }
}
