using System.IO;
using System.Linq;
using IxMilia.Dxf;
using IxMilia.Dxf.Entities;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using Xunit;

namespace BeamScribe.Core.Tests;

public class ImportValidationTests
{
    private static ImportOptions DefaultBedOptions() => new()
    {
        WorkAreaWidthMm = 400,
        WorkAreaHeightMm = 400,
        PlaceAtOriginMm = new Point2D(10, 10)
    };

    [Fact]
    public void CleanDxf_MillimetersClosedWithinBed_ProducesZeroIssues()
    {
        var dxf = new DxfFile();
        dxf.Header.DefaultDrawingUnits = DxfUnits.Millimeters;
        dxf.Entities.Add(new DxfCircle(new DxfPoint(50, 50, 0), 25) { Layer = "CUT" });

        var doc = LaserDocument.CreateDefault();
        var res = new DxfImporter().ImportDxf(dxf, "CleanDxf", doc, DefaultBedOptions());

        Assert.True(res.HasGeometry);
        Assert.False(res.HasIssues);
        Assert.Equal("DXF", res.Summary.FileFormat);
        Assert.Equal("Millimeters", res.Summary.DetectedUnits);
        Assert.Equal(1, res.Summary.ClosedPathCount);
        Assert.Equal(0, res.Summary.OpenPathCount);
    }

    [Fact]
    public void CleanSvg_PhysicalMmWithinBed_ProducesZeroIssues()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100mm" height="50mm" viewBox="0 0 100 50">
              <rect x="5" y="5" width="40" height="20" stroke="#DC2626" fill="none" />
              <line x1="10" y1="35" x2="90" y2="35" stroke="#2563EB" fill="none" />
            </svg>
            """;

        var doc = LaserDocument.CreateDefault();
        var res = new SvgImporter().ImportXml(svg, "CleanSvg", doc, DefaultBedOptions());

        Assert.True(res.HasGeometry);
        Assert.False(res.HasIssues);
        Assert.Equal("SVG", res.Summary.FileFormat);
        Assert.Equal("mm (viewBox)", res.Summary.DetectedUnits);
    }

    [Fact]
    public void DxfUnitless_EmitsUnitlessWarningWithAffinityGuidance()
    {
        var dxf = new DxfFile();
        dxf.Header.DefaultDrawingUnits = DxfUnits.Unitless;
        dxf.Entities.Add(new DxfCircle(new DxfPoint(20, 20, 0), 10) { Layer = "CUT" });

        var doc = LaserDocument.CreateDefault();
        var res = new DxfImporter().ImportDxf(dxf, "Unitless", doc, DefaultBedOptions());

        var issue = Assert.Single(res.Issues, i => i.Code == "DXF_UNITLESS");
        Assert.Equal(ImportIssueSeverity.Warning, issue.Severity);
        Assert.Contains("Affinity Designer", issue.Remediation);
    }

    [Fact]
    public void DxfUnsupportedEntities_GroupsTextHatchAndMissingBlock()
    {
        var dxf = new DxfFile();
        dxf.Header.DefaultDrawingUnits = DxfUnits.Millimeters;
        dxf.Entities.Add(new DxfCircle(new DxfPoint(20, 20, 0), 10));
        dxf.Entities.Add(new DxfText { Value = "Hello" });
        dxf.Entities.Add(new DxfMText { Text = "World" });
        dxf.Entities.Add(new DxfHatch());
        dxf.Entities.Add(new DxfInsert { Name = "MissingLogo" });

        var doc = LaserDocument.CreateDefault();
        var res = new DxfImporter().ImportDxf(dxf, "Unsupported", doc, DefaultBedOptions());

        var textIssue = Assert.Single(res.Issues, i => i.Code == "DXF_TEXT_SKIPPED");
        Assert.Equal(2, textIssue.Count);
        Assert.Contains("Convert to Curves", textIssue.Remediation);

        Assert.Contains(res.Issues, i => i.Code == "DXF_HATCH_SKIPPED" && i.Count == 1);
        Assert.Contains(res.Issues, i => i.Code == "DXF_MISSING_BLOCK" && i.Details.Contains("MissingLogo"));
    }

    [Fact]
    public void DxfCorruptFile_ReturnsParseErrorWithoutThrowing()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"beamscribe-corrupt-{Guid.NewGuid():N}.dxf");
        try
        {
            File.WriteAllText(tempPath, "NOT A VALID DXF FILE\n12345\nGARBAGE");
            var doc = LaserDocument.CreateDefault();

            var res = new DxfImporter().ImportFile(tempPath, doc, DefaultBedOptions());

            Assert.False(res.HasGeometry);
            var err = Assert.Single(res.Issues, i => i.Code == "DXF_PARSE_ERROR");
            Assert.Equal(ImportIssueSeverity.Error, err.Severity);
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
    public void Dxf3DCoordinates_EmitsFlattenedWarning()
    {
        var dxf = new DxfFile();
        dxf.Header.DefaultDrawingUnits = DxfUnits.Millimeters;
        dxf.Entities.Add(new DxfLine(new DxfPoint(0, 0, 0), new DxfPoint(20, 0, 15)));

        var doc = LaserDocument.CreateDefault();
        var res = new DxfImporter().ImportDxf(dxf, "ThreeD", doc, DefaultBedOptions());

        Assert.Contains(res.Issues, i => i.Code == "DXF_3D_FLATTENED" && i.Severity == ImportIssueSeverity.Warning);
    }

    [Fact]
    public void SvgAffinityPercentViewBox_EmitsViewBoxWarning()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100%" height="100%" viewBox="0 0 200 100">
              <rect x="10" y="10" width="80" height="40" stroke="#DC2626" fill="none" />
            </svg>
            """;

        var doc = LaserDocument.CreateDefault();
        var res = new SvgImporter().ImportXml(svg, "AffinityViewBox", doc, DefaultBedOptions());

        var issue = Assert.Single(res.Issues, i => i.Code == "SVG_VIEWBOX_PERCENT_UNITS");
        Assert.Contains("Set ViewBox", issue.Remediation);
        Assert.Contains("96", issue.Remediation);
    }

    [Fact]
    public void SvgPxOnly_EmitsDpiWarning()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="200px" height="100px" viewBox="0 0 200 100">
              <rect x="10" y="10" width="80" height="40" stroke="#DC2626" fill="none" />
            </svg>
            """;

        var doc = LaserDocument.CreateDefault();
        var res = new SvgImporter().ImportXml(svg, "PxOnly", doc, DefaultBedOptions());

        Assert.Contains(res.Issues, i => i.Code == "SVG_PX_UNITS_DPI" && i.Severity == ImportIssueSeverity.Warning);
    }

    [Fact]
    public void SvgUnsupportedFeatures_DetectsImageClipCssTextBrokenUseAndInvalidPath()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100mm" height="100mm" viewBox="0 0 100 100">
              <defs><style>.cut { stroke: red; }</style></defs>
              <image href="photo.png" width="20" height="20" />
              <rect class="cut" x="10" y="10" width="30" height="30" clip-path="url(#c1)" fill="none" />
              <text x="10" y="60">Laser</text>
              <use href="#missingSym" x="5" y="5" />
              <path d="INVALID COMMANDS ???" stroke="#DC2626" fill="none" />
            </svg>
            """;

        var doc = LaserDocument.CreateDefault();
        var res = new SvgImporter().ImportXml(svg, "SvgFeatures", doc, DefaultBedOptions());

        Assert.Contains(res.Issues, i => i.Code == "SVG_RASTER_IMAGE" && i.Count == 1);
        Assert.Contains(res.Issues, i => i.Code == "SVG_CLIP_MASK_FILTER" && i.Count == 1);
        Assert.Contains(res.Issues, i => i.Code == "SVG_CSS_STYLE_BLOCK");
        Assert.Contains(res.Issues, i => i.Code == "SVG_LIVE_TEXT" && i.Count == 1);
        Assert.Contains(res.Issues, i => i.Code == "SVG_BROKEN_USE" && i.Count == 1);
        Assert.Contains(res.Issues, i => i.Code == "SVG_INVALID_PATH" && i.Severity == ImportIssueSeverity.Error);
    }

    [Fact]
    public void SvgCorruptXml_ReturnsParseError()
    {
        var doc = LaserDocument.CreateDefault();
        var res = new SvgImporter().ImportXml("<svg><rect></svg>", "Corrupt", doc, DefaultBedOptions());

        Assert.False(res.HasGeometry);
        var err = Assert.Single(res.Issues, i => i.Code == "SVG_PARSE_ERROR");
        Assert.Equal(ImportIssueSeverity.Error, err.Severity);
    }

    [Fact]
    public void SharedValidator_DetectsDuplicatesNearClosedGapsOpenFillBedOverflowTinyAndHighDensity()
    {
        var doc = LaserDocument.CreateDefault();

        // 1. Duplicate overlapping squares + near-closed 0.5mm gap open path + open path on Fill layer
        const string dupAndGapSvg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100mm" height="100mm" viewBox="0 0 100 100">
              <rect x="10" y="10" width="30" height="30" stroke="#DC2626" fill="none" />
              <rect x="10" y="10" width="30" height="30" stroke="#DC2626" fill="none" />
              <path d="M 50 10 L 80 10 L 80 40 L 50 40 L 50 10.5" stroke="none" fill="#059669" />
            </svg>
            """;
        var dupRes = new SvgImporter().ImportXml(dupAndGapSvg, "DupAndGap", doc, DefaultBedOptions());
        Assert.Contains(dupRes.Issues, i => i.Code == "DUPLICATE_SEGMENTS");
        Assert.Contains(dupRes.Issues, i => i.Code == "NEAR_CLOSED_GAPS");
        Assert.Contains(dupRes.Issues, i => i.Code == "OPEN_PATHS_ON_FILL");

        // 2. Exceeds bed dimensions
        const string oversizedSvg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="600mm" height="600mm" viewBox="0 0 600 600">
              <rect x="10" y="10" width="500" height="200" stroke="#DC2626" fill="none" />
            </svg>
            """;
        var overRes = new SvgImporter().ImportXml(oversizedSvg, "Oversized", doc, DefaultBedOptions());
        Assert.Contains(overRes.Issues, i => i.Code == "EXCEEDS_WORK_AREA");

        // 3. Tiny geometry (< 1 mm)
        const string tinySvg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="10mm" height="10mm" viewBox="0 0 10 10">
              <rect x="1" y="1" width="0.2" height="0.2" stroke="#DC2626" fill="none" />
            </svg>
            """;
        var tinyRes = new SvgImporter().ImportXml(tinySvg, "Tiny", doc, DefaultBedOptions());
        Assert.Contains(tinyRes.Issues, i => i.Code == "TINY_GEOMETRY");

        // 4. Empty geometry SVG
        const string emptySvg = """<svg xmlns="http://www.w3.org/2000/svg" width="100mm" height="100mm" viewBox="0 0 100 100"/>""";
        var emptyRes = new SvgImporter().ImportXml(emptySvg, "Empty", doc, DefaultBedOptions());
        Assert.Contains(emptyRes.Issues, i => i.Code == "EMPTY_GEOMETRY" && i.Severity == ImportIssueSeverity.Error);

        // 5. High vertex density DXF polyline (>4000 vertices)
        var denseDxf = new DxfFile();
        denseDxf.Header.DefaultDrawingUnits = DxfUnits.Millimeters;
        var verts = Enumerable.Range(0, 4100)
            .Select(i => new DxfLwPolylineVertex { X = i * 0.02, Y = (i % 2) * 0.05 })
            .ToArray();
        denseDxf.Entities.Add(new DxfLwPolyline(verts));
        var denseRes = new DxfImporter().ImportDxf(denseDxf, "Dense", doc, DefaultBedOptions());
        Assert.Contains(denseRes.Issues, i => i.Code == "HIGH_VERTEX_DENSITY");
    }
}
