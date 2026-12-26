using BeamScribe.Core.Geometry;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Tests;

public class ImportPipelineHelpersTests
{
    [Fact]
    public void ValidateFileSize_WithinOrAtLimit_DoesNotThrow()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"beamscribe-size-ok-{Guid.NewGuid():N}.tmp");
        try
        {
            const long maxBytes = 2L * 1024 * 1024;
            using (var fs = File.Create(tempPath))
            {
                fs.SetLength(maxBytes);
            }

            var ex = Record.Exception(() => ImportPipelineHelpers.ValidateFileSize(tempPath, maxBytes, "SVG"));
            Assert.Null(ex);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    [Fact]
    public void ValidateFileSize_ExceedingLimit_ThrowsInvalidDataExceptionWithExpectedMessage()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"beamscribe-size-over-{Guid.NewGuid():N}.tmp");
        try
        {
            const long maxBytes = 2L * 1024 * 1024;
            using (var fs = File.Create(tempPath))
            {
                fs.SetLength(maxBytes + 1);
            }

            var ex = Assert.Throws<InvalidDataException>(() => ImportPipelineHelpers.ValidateFileSize(tempPath, maxBytes, "SVG"));
            Assert.Equal("SVG file exceeds maximum supported size of 2 MB.", ex.Message);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    [Fact]
    public void SvgImporter_ImportFile_ExceedingMaxSvgFileBytes_ReturnsParseErrorResult()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"beamscribe-oversized-{Guid.NewGuid():N}.svg");
        try
        {
            using (var fs = File.Create(tempPath))
            {
                fs.SetLength(SvgImporter.MaxSvgFileBytes + 1);
            }

            var doc = LaserDocument.CreateDefault();
            var result = new SvgImporter().ImportFile(tempPath, doc);

            Assert.False(result.HasGeometry);
            Assert.True(result.HasErrors);
            Assert.Equal("SVG", result.Summary.FileFormat);
            Assert.Equal("Unknown", result.Summary.DetectedUnits);
            Assert.Equal(Path.GetFileNameWithoutExtension(tempPath), result.RootGroup.Name);
            var issue = Assert.Single(result.Issues, i => i.Code == "SVG_PARSE_ERROR");
            Assert.Equal(ImportIssueSeverity.Error, issue.Severity);
            Assert.Equal("Failed to parse SVG file", issue.Title);
            Assert.Equal("SVG file exceeds maximum supported size of 50 MB.", issue.Details);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    [Fact]
    public void DxfImporter_ImportFile_ExceedingMaxDxfFileBytes_ReturnsParseErrorResult()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"beamscribe-oversized-{Guid.NewGuid():N}.dxf");
        try
        {
            using (var fs = File.Create(tempPath))
            {
                fs.SetLength(DxfImporter.MaxDxfFileBytes + 1);
            }

            var doc = LaserDocument.CreateDefault();
            var result = new DxfImporter().ImportFile(tempPath, doc);

            Assert.False(result.HasGeometry);
            Assert.True(result.HasErrors);
            Assert.Equal("DXF", result.Summary.FileFormat);
            Assert.Equal("Unknown", result.Summary.DetectedUnits);
            Assert.Equal(Path.GetFileNameWithoutExtension(tempPath), result.RootGroup.Name);
            var issue = Assert.Single(result.Issues, i => i.Code == "DXF_PARSE_ERROR");
            Assert.Equal(ImportIssueSeverity.Error, issue.Severity);
            Assert.Equal("Failed to parse DXF file", issue.Title);
            Assert.Equal("DXF file exceeds maximum supported size of 100 MB.", issue.Details);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    [Fact]
    public void AlignShapesToOrigin_ShiftsCombinedBoundsAndPreservesExistingTransforms()
    {
        var shapeA = new PathShape
        {
            Name = "A",
            Transform = Matrix2D.CreateTranslation(20, 30),
            SubPaths =
            [
                new Polyline2D([new Point2D(0, 0), new Point2D(10, 0), new Point2D(10, 5), new Point2D(0, 5)], isClosed: true)
            ]
        };
        var shapeB = new PathShape
        {
            Name = "B",
            Transform = Matrix2D.CreateScale(2, 2),
            SubPaths =
            [
                new Polyline2D([new Point2D(15, 20), new Point2D(25, 20), new Point2D(25, 25), new Point2D(15, 25)], isClosed: true)
            ]
        };

        var shapes = new List<ShapeItem> { shapeA, shapeB };
        var options = new ImportOptions { PlaceAtOriginMm = new Point2D(10, 15) };

        ImportPipelineHelpers.AlignShapesToOrigin(shapes, options);

        var boundsA = shapeA.GetWorldBounds(options.CurveToleranceMm);
        var boundsB = shapeB.GetWorldBounds(options.CurveToleranceMm);
        var combined = boundsA.Union(boundsB);

        Assert.Equal(10.0, combined.MinX, 6);
        Assert.Equal(15.0, combined.MinY, 6);
        Assert.Equal(10.0, boundsA.Width, 6);
        Assert.Equal(5.0, boundsA.Height, 6);
        Assert.Equal(20.0, boundsB.Width, 6);
        Assert.Equal(10.0, boundsB.Height, 6);
        Assert.Equal(20.0, boundsB.MinX, 6);
        Assert.Equal(25.0, boundsB.MinY, 6);
    }

    [Fact]
    public void AlignShapesToOrigin_EmptyOrDegenerateShapes_DoesNotThrow()
    {
        var options = new ImportOptions { PlaceAtOriginMm = new Point2D(5, 5) };
        ImportPipelineHelpers.AlignShapesToOrigin([], options);

        var emptyShape = new PathShape { Name = "Empty", Transform = Matrix2D.CreateTranslation(3, 4) };
        ImportPipelineHelpers.AlignShapesToOrigin([emptyShape], options);

        Assert.Equal(Matrix2D.CreateTranslation(3, 4), emptyShape.Transform);
    }

    [Fact]
    public void CreateImportResult_AppliesFallbackGroupNameDefaultLayerAndCollections()
    {
        var doc = LaserDocument.CreateDefault();
        var defaultLayerId = doc.EnsureDefaultLayer().Id;
        var children = new List<ShapeItem> { new PathShape { Name = "P1", LayerId = defaultLayerId } };
        var createdLayers = new List<LaserLayer> { new() { Name = "Custom" } };

        var fallbackResult = ImportPipelineHelpers.CreateImportResult("   ", "SVG Import", doc, children, createdLayers);
        Assert.Equal("SVG Import", fallbackResult.RootGroup.Name);
        Assert.Equal(defaultLayerId, fallbackResult.RootGroup.LayerId);
        Assert.Same(children, fallbackResult.RootGroup.Children);
        Assert.Same(createdLayers, fallbackResult.CreatedLayers);

        var namedResult = ImportPipelineHelpers.CreateImportResult("Logo", "SVG Import", doc, children, createdLayers);
        Assert.Equal("Logo", namedResult.RootGroup.Name);
    }

    [Fact]
    public void BuildParseErrorResult_PopulatesFallbackGroupSummaryAndErrorIssue()
    {
        var doc = LaserDocument.CreateDefault();
        var defaultLayerId = doc.EnsureDefaultLayer().Id;
        var exception = new InvalidDataException("Bad payload");

        var result = ImportPipelineHelpers.BuildParseErrorResult(
            string.Empty,
            "DXF Import",
            "DXF",
            "DXF_PARSE_ERROR",
            "Failed to parse DXF file",
            "Re-export as ASCII DXF.",
            exception,
            doc);

        Assert.False(result.HasGeometry);
        Assert.True(result.HasErrors);
        Assert.Equal("DXF Import", result.RootGroup.Name);
        Assert.Equal(defaultLayerId, result.RootGroup.LayerId);
        Assert.Equal("DXF", result.Summary.FileFormat);
        Assert.Equal("Unknown", result.Summary.DetectedUnits);

        var issue = Assert.Single(result.Issues);
        Assert.Equal(ImportIssueSeverity.Error, issue.Severity);
        Assert.Equal("DXF_PARSE_ERROR", issue.Code);
        Assert.Equal("Failed to parse DXF file", issue.Title);
        Assert.Equal("Bad payload", issue.Details);
        Assert.Equal("Re-export as ASCII DXF.", issue.Remediation);
    }

    [Fact]
    public void AlignShapesToOrigin_WhenAlreadyAtOrigin_PreservesIdentityAndBoundsCache()
    {
        var poly = new Polyline2D(
            [new Point2D(10, 15), new Point2D(20, 15), new Point2D(20, 25)],
            isClosed: true);
        var shape = new PathShape
        {
            Name = "AlreadyAligned",
            Transform = Matrix2D.Identity,
            SubPaths = [poly]
        };

        var options = new ImportOptions { PlaceAtOriginMm = new Point2D(10, 15) };
        ImportPipelineHelpers.AlignShapesToOrigin([shape], options);

        Assert.Equal(Matrix2D.Identity, shape.Transform);
        Assert.False(shape.HasCachedWorldPolylines(options.CurveToleranceMm));

        var cached = shape.GetCachedWorldPolylines(shape.Transform, options.CurveToleranceMm);
        Assert.Single(cached);
        Assert.Same(poly, cached[0]);
    }

    [Fact]
    public void AlignShapesToOrigin_100kVertexPathShape_AllocatesNearZeroBytesPerVertex()
    {
        const int vertexCount = 100_000;
        var pts = new Point2D[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            pts[i] = new Point2D(25.0 + i * 0.01, 40.0 + (i % 100) * 0.1);
        }

        var poly = new Polyline2D(pts, isClosed: false);
        var options = new ImportOptions { PlaceAtOriginMm = new Point2D(5, 5), CurveToleranceMm = 0.05 };

        // Warmup JIT
        var warmupShape = new PathShape { SubPaths = [poly], Transform = Matrix2D.Identity };
        ImportPipelineHelpers.AlignShapesToOrigin([warmupShape], options);

        var shape = new PathShape { SubPaths = [poly], Transform = Matrix2D.Identity };
        var shapes = new List<ShapeItem>(1) { shape };

        long before = GC.GetAllocatedBytesForCurrentThread();
        ImportPipelineHelpers.AlignShapesToOrigin(shapes, options);
        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;

        // A 100,000-vertex Point2D[] copy would allocate ~1.6 MB; allocation-free bounds should be O(shape count).
        Assert.True(
            allocatedBytes < 4096,
            $"Expected AlignShapesToOrigin on {vertexCount} vertices to allocate < 4096 bytes, actual: {allocatedBytes} bytes.");
        Assert.False(shape.HasCachedWorldPolylines(options.CurveToleranceMm));

        var alignedBounds = shape.GetWorldBounds(options.CurveToleranceMm);
        Assert.Equal(5.0, alignedBounds.MinX, 6);
        Assert.Equal(5.0, alignedBounds.MinY, 6);
    }
}
