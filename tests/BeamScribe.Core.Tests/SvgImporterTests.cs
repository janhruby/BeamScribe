using System.Diagnostics;
using System.Linq;
using System.Text;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;
using Xunit;

namespace BeamScribe.Core.Tests;

public class SvgImporterTests
{
    [Fact]
    public void ImportXml_WithMillimeterViewBoxAndNestedGroup_PreservesSizeAndUprightOrientation()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100mm" height="50mm" viewBox="0 0 100 50">
              <g transform="translate(10, 5)">
                <rect x="0" y="0" width="40" height="20" stroke="#FF0000" fill="none" />
                <circle cx="70" cy="20" r="10" stroke="#0000FF" fill="none" />
              </g>
              <path d="M 10 35 L 90 35" stroke="#000000" fill="none" />
            </svg>
            """;

        var doc = LaserDocument.CreateDefault();
        var importer = new SvgImporter();
        var result = importer.ImportXml(svg, "TestSvg", doc, new ImportOptions
        {
            AutoMapLayers = true,
            PlaceAtOriginMm = new Point2D(10, 10)
        });

        Assert.Equal(3, result.RootGroup.Children.Count);
        var bounds = result.RootGroup.GetWorldBounds();
        Assert.Equal(10.0, bounds.MinX, 1);
        Assert.Equal(10.0, bounds.MinY, 1);
        Assert.Equal(80.0, bounds.Width, 1);
        Assert.Equal(30.0, bounds.Height, 1);

        // Verify Y-flip: in SVG, rect was at y=5..25 (top), path at y=35 (bottom).
        // After Y-flip to world Y-up, rect should be ABOVE path (higher Y).
        var rectBounds = result.RootGroup.Children[0].GetWorldBounds();
        var pathBounds = result.RootGroup.Children[2].GetWorldBounds();
        Assert.True(rectBounds.MinY > pathBounds.MaxY);
    }

    [Fact]
    public void ImportXml_WithPxAndInches_ScalesCorrectly()
    {
        // 1in x 1in at 96 DPI viewBox 0..96
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="1in" height="1in" viewBox="0 0 96 96">
              <rect x="0" y="0" width="96" height="96" fill="#00AA00" />
            </svg>
            """;

        var doc = LaserDocument.CreateDefault();
        var res = new SvgImporter().ImportXml(svg, "Inch", doc, new ImportOptions { PlaceAtOriginMm = Point2D.Zero });
        var b = res.RootGroup.GetWorldBounds();

        Assert.Equal(25.4, b.Width, 2);
        Assert.Equal(25.4, b.Height, 2);

        // Element with fill and no stroke maps to Fill layer
        var layer = doc.GetLayer(res.RootGroup.Children[0].LayerId);
        Assert.NotNull(layer);
        Assert.Equal(LaserOperationMode.Fill, layer!.Mode);
    }

    [Fact]
    public void ImportXml_FlattenOption_AssignsTargetLayer()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="50mm" height="50mm" viewBox="0 0 50 50">
              <rect x="5" y="5" width="20" height="20" stroke="#123456" fill="none" />
              <polygon points="30,5 45,5 40,25" stroke="#654321" fill="none" />
            </svg>
            """;

        var doc = LaserDocument.CreateDefault();
        var target = doc.Layers.Last();
        var res = new SvgImporter().ImportXml(svg, "Flat", doc, new ImportOptions
        {
            AutoMapLayers = false,
            TargetLayerId = target.Id
        });

        Assert.Empty(res.CreatedLayers);
        Assert.All(res.RootGroup.Children, c => Assert.Equal(target.Id, c.LayerId));
    }

    [Fact]
    public void ImportXml_DtdEntityExpansionBomb_FailsSafelyWithoutExpanding()
    {
        const string svg = """
            <!DOCTYPE svg [
              <!ENTITY lol "aaaa">
            ]>
            <svg xmlns="http://www.w3.org/2000/svg" width="50mm" height="50mm" viewBox="0 0 50 50">
              <text x="5" y="20">&lol;</text>
            </svg>
            """;

        var doc = LaserDocument.CreateDefault();
        var result = new SvgImporter().ImportXml(svg, "Bomb", doc);

        Assert.True(result.HasErrors);
        Assert.Contains(result.Issues, i => i.Code == "SVG_PARSE_ERROR");
    }

    [Fact]
    public void ImportXml_BenignSvgDoctypeHeader_ImportsSuccessfully()
    {
        const string svg = """
            <?xml version="1.0" encoding="utf-8"?>
            <!DOCTYPE svg PUBLIC "-//W3C//DTD SVG 1.1//EN" "http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd">
            <svg xmlns="http://www.w3.org/2000/svg" width="40mm" height="20mm" viewBox="0 0 40 20">
              <rect x="0" y="0" width="40" height="20" stroke="#FF0000" fill="none" />
            </svg>
            """;

        var doc = LaserDocument.CreateDefault();
        var result = new SvgImporter().ImportXml(svg, "DoctypeOk", doc);

        Assert.False(result.HasErrors);
        Assert.Single(result.RootGroup.Children);
    }

    [Fact]
    public void ImportXml_SelfReferentialUseCycle_StopsImmediatelyAndEmitsWarning()
    {
        const string svg = """<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100"><defs><g id="a"><use href="#a"/><use href="#a"/><image/></g></defs><use href="#a"/></svg>""";

        var doc = LaserDocument.CreateDefault();
        var sw = Stopwatch.StartNew();
        var result = new SvgImporter().ImportXml(svg, "CyclicUse", doc);
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds < 2000, $"Expected cyclic SVG import to finish quickly, took {sw.ElapsedMilliseconds} ms.");

        var rasterIssue = Assert.Single(result.Issues, i => i.Code == "SVG_RASTER_IMAGE");
        Assert.Equal(1, rasterIssue.Count);

        var cycleIssue = Assert.Single(result.Issues, i => i.Code == "SVG_CYCLIC_USE");
        Assert.Equal(ImportIssueSeverity.Warning, cycleIssue.Severity);
        Assert.Equal(2, cycleIssue.Count);
        Assert.DoesNotContain(result.Issues, i => i.Code == "SVG_ELEMENT_LIMIT_EXCEEDED");
    }

    [Fact]
    public void ImportXml_IndirectXlinkHrefUseCycle_StopsImmediatelyAndEmitsWarning()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="100mm" height="100mm" viewBox="0 0 100 100">
              <defs>
                <g id="a"><use xlink:href="#b"/><image/></g>
                <g id="b"><use xlink:href="#a"/><image/></g>
              </defs>
              <use xlink:href="#a"/>
            </svg>
            """;

        var doc = LaserDocument.CreateDefault();
        var result = new SvgImporter().ImportXml(svg, "IndirectCycle", doc);

        var rasterIssue = Assert.Single(result.Issues, i => i.Code == "SVG_RASTER_IMAGE");
        Assert.Equal(2, rasterIssue.Count);

        var cycleIssue = Assert.Single(result.Issues, i => i.Code == "SVG_CYCLIC_USE");
        Assert.Equal(ImportIssueSeverity.Warning, cycleIssue.Severity);
        Assert.Equal(1, cycleIssue.Count);
    }

    [Fact]
    public void ImportXml_SiblingUseReferencesToSameId_ExpandsAllWithoutCycleWarning()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="100mm" height="100mm" viewBox="0 0 100 100">
              <defs>
                <g id="item"><image/></g>
              </defs>
              <use href="#item" x="0" y="0"/>
              <use xlink:href="#item" x="10" y="0"/>
              <use href="#item" x="20" y="0"/>
            </svg>
            """;

        var doc = LaserDocument.CreateDefault();
        var result = new SvgImporter().ImportXml(svg, "SiblingUse", doc);

        var rasterIssue = Assert.Single(result.Issues, i => i.Code == "SVG_RASTER_IMAGE");
        Assert.Equal(3, rasterIssue.Count);
        Assert.DoesNotContain(result.Issues, i => i.Code == "SVG_CYCLIC_USE");
        Assert.DoesNotContain(result.Issues, i => i.Code == "SVG_ELEMENT_LIMIT_EXCEEDED");
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(15, false)]
    public void ImportXml_AcyclicUseDagExceedingBudget_CompletesQuicklyAndEmitsElementLimitWarning(int levels, bool expectsLeafVisits)
    {
        var sb = new StringBuilder();
        sb.Append("""<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100"><defs>""");
        sb.Append("""<g id="g0"><image/></g>""");
        for (int i = 1; i <= levels; i++)
        {
            sb.Append($"""<g id="g{i}">""");
            for (int j = 0; j < 4; j++)
            {
                sb.Append($"""<use href="#g{i - 1}"/>""");
            }
            sb.Append("</g>");
        }
        sb.Append($"""</defs><use href="#g{levels}"/></svg>""");

        var doc = LaserDocument.CreateDefault();
        var sw = Stopwatch.StartNew();
        var result = new SvgImporter().ImportXml(sb.ToString(), "DagBomb", doc);
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds < 2000, $"Expected acyclic DAG import to be bounded and finish quickly, took {sw.ElapsedMilliseconds} ms.");

        var limitIssue = Assert.Single(result.Issues, i => i.Code == "SVG_ELEMENT_LIMIT_EXCEEDED");
        Assert.Equal(ImportIssueSeverity.Warning, limitIssue.Severity);

        int rasterCount = result.Issues.FirstOrDefault(i => i.Code == "SVG_RASTER_IMAGE")?.Count ?? 0;
        Assert.InRange(rasterCount, expectsLeafVisits ? 1 : 0, SvgImporter.MaxTraversedElements);
        Assert.DoesNotContain(result.Issues, i => i.Code == "SVG_CYCLIC_USE");
    }

    [Fact]
    public void ImportXml_InlineStyleOverridesPresentationAttributes_UsesInlineColorsAndMode()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100mm" height="50mm" viewBox="0 0 100 50">
              <rect id="fillOverride" x="0" y="0" width="20" height="20" stroke="#FF0000" fill="none" style="stroke: none; fill: #00FF00" />
              <rect id="strokeOverride" x="30" y="0" width="20" height="20" fill="#0000FF" style="stroke: #FF00FF; fill: none" />
            </svg>
            """;

        var doc = LaserDocument.CreateDefault();
        var result = new SvgImporter().ImportXml(svg, "StyleOverride", doc, new ImportOptions { AutoMapLayers = true });

        Assert.Equal(2, result.RootGroup.Children.Count);

        var fillLayer = doc.GetLayer(result.RootGroup.Children[0].LayerId);
        Assert.NotNull(fillLayer);
        Assert.Equal("#00FF00", fillLayer!.ColorHex);
        Assert.Equal(LaserOperationMode.Fill, fillLayer.Mode);

        var strokeLayer = doc.GetLayer(result.RootGroup.Children[1].LayerId);
        Assert.NotNull(strokeLayer);
        Assert.Equal("#FF00FF", strokeLayer!.ColorHex);
        Assert.Equal(LaserOperationMode.Line, strokeLayer.Mode);
    }

    [Fact]
    public void ImportXml_DisplayAndVisibilityHidden_SkipsElementsAcrossAttributesAndInlineStyle()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100mm" height="100mm" viewBox="0 0 100 100">
              <rect id="visible" x="0" y="0" width="10" height="10" stroke="#000000" fill="none" />
              <rect id="attrDisplayNone" display="none" x="15" y="0" width="10" height="10" />
              <rect id="attrVisibilityHidden" visibility="hidden" x="30" y="0" width="10" height="10" />
              <rect id="attrVisibilityCollapse" visibility="collapse" x="45" y="0" width="10" height="10" />
              <rect id="styleDisplayNone" style="display: none" x="60" y="0" width="10" height="10" />
              <rect id="styleVisibilityHidden" style="visibility: hidden" x="75" y="0" width="10" height="10" />
              <rect id="styleVisibilityCollapse" style="visibility: collapse" x="0" y="20" width="10" height="10" />
              <g style="display: none">
                <rect id="hiddenGroupChild" x="15" y="20" width="10" height="10" />
              </g>
            </svg>
            """;

        var doc = LaserDocument.CreateDefault();
        var result = new SvgImporter().ImportXml(svg, "Visibility", doc);

        var imported = Assert.Single(result.RootGroup.Children);
        Assert.Equal("visible", imported.Name);
    }

    [Fact]
    public void ImportXml_ClipMaskAndFilter_CountsNonNoneAttributesAndInlineStyles()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100mm" height="100mm" viewBox="0 0 100 100">
              <rect x="0" y="0" width="10" height="10" clip-path="url(#c1)" />
              <rect x="15" y="0" width="10" height="10" mask="url(#m1)" />
              <rect x="30" y="0" width="10" height="10" filter="url(#f1)" />
              <rect x="45" y="0" width="10" height="10" style="clip-path: url(#c1)" />
              <rect x="60" y="0" width="10" height="10" style="mask: url(#m1)" />
              <rect x="75" y="0" width="10" height="10" style="filter: url(#f1)" />
              <rect x="0" y="20" width="10" height="10" clip-path="none" mask="none" filter="none" style="clip-path: none; mask: none; filter: none" />
            </svg>
            """;

        var doc = LaserDocument.CreateDefault();
        var result = new SvgImporter().ImportXml(svg, "ClipMaskFilter", doc);

        Assert.Equal(7, result.RootGroup.Children.Count);
        var issue = Assert.Single(result.Issues, i => i.Code == "SVG_CLIP_MASK_FILTER");
        Assert.Equal(ImportIssueSeverity.Warning, issue.Severity);
        Assert.Equal(6, issue.Count);
    }

    [Fact]
    public void ImportXml_PhysicalUnitLengthsOnShapes_ConvertsAccuratelyToMillimeters()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg">
              <rect id="mmCm" x="0" y="0" width="25mm" height="2cm" />
              <rect id="inPt" x="0" y="0" width="1in" height="72pt" />
              <rect id="pcPx" x="0" y="0" width="6pc" height="96px" />
            </svg>
            """;

        var doc = LaserDocument.CreateDefault();
        var result = new SvgImporter().ImportXml(svg, "PhysicalUnits", doc, new ImportOptions { PlaceAtOriginMm = Point2D.Zero });

        Assert.Equal(3, result.RootGroup.Children.Count);

        var mmCmBounds = result.RootGroup.Children[0].GetWorldBounds();
        Assert.Equal(25.0, mmCmBounds.Width, 2);
        Assert.Equal(20.0, mmCmBounds.Height, 2);

        var inPtBounds = result.RootGroup.Children[1].GetWorldBounds();
        Assert.Equal(25.4, inPtBounds.Width, 2);
        Assert.Equal(25.4, inPtBounds.Height, 2);

        var pcPxBounds = result.RootGroup.Children[2].GetWorldBounds();
        Assert.Equal(25.4, pcPxBounds.Width, 2);
        Assert.Equal(25.4, pcPxBounds.Height, 2);
    }

    [Fact]
    public void ImportXml_PercentageLengths_FallbackOnShapeAttributesAndResolveOnViewport()
    {
        const string shapePercentSvg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100mm" height="100mm" viewBox="0 0 100 100">
              <rect id="degeneratePercentSize" x="0" y="0" width="50%" height="50% " />
              <rect id="percentOriginWithNumericSize" x="10%" y="20%" width="30" height="40" />
            </svg>
            """;

        var shapeDoc = LaserDocument.CreateDefault();
        var shapeResult = new SvgImporter().ImportXml(shapePercentSvg, "ShapePercent", shapeDoc, new ImportOptions { PlaceAtOriginMm = Point2D.Zero });

        var imported = Assert.Single(shapeResult.RootGroup.Children);
        Assert.Equal("percentOriginWithNumericSize", imported.Name);
        var shapeBounds = imported.GetWorldBounds();
        Assert.Equal(30.0, shapeBounds.Width, 2);
        Assert.Equal(40.0, shapeBounds.Height, 2);

        const string viewportPercentSvg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100%" height="100%" viewBox="0 0 96 48">
              <rect x="0" y="0" width="96" height="48" />
            </svg>
            """;

        var viewportDoc = LaserDocument.CreateDefault();
        var viewportResult = new SvgImporter().ImportXml(viewportPercentSvg, "ViewportPercent", viewportDoc, new ImportOptions { PlaceAtOriginMm = Point2D.Zero });

        Assert.Contains(viewportResult.Issues, i => i.Code == "SVG_VIEWBOX_PERCENT_UNITS");
        var viewportBounds = viewportResult.RootGroup.GetWorldBounds();
        Assert.Equal(25.4, viewportBounds.Width, 2);
        Assert.Equal(12.7, viewportBounds.Height, 2);
    }

    [Fact]
    public void ImportXml_OversizedTextFontSize_BoundsFontSizeAndCompletesWithinVertexBudget()
    {
        string repeated = new string('O', 50);
        string svg = $"""
            <svg xmlns="http://www.w3.org/2000/svg" width="100mm" height="100mm" viewBox="0 0 100 100">
              <text x="0" y="50" font-size="1000000">{repeated}</text>
            </svg>
            """;

        var doc = LaserDocument.CreateDefault();
        var sw = Stopwatch.StartNew();
        var result = new SvgImporter().ImportXml(svg, "HugeText", doc);
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds < 5000, $"Expected oversized SVG <text> import to stay bounded, took {sw.ElapsedMilliseconds} ms.");
        var issue = Assert.Single(result.Issues, i => i.Code == "SVG_TEXT_LIMIT_EXCEEDED");
        Assert.Equal(ImportIssueSeverity.Warning, issue.Severity);
        Assert.Equal(1, issue.Count);
        Assert.DoesNotContain(result.Issues, i => i.Code == "SVG_VERTEX_LIMIT_EXCEEDED");

        int totalVertices = result.RootGroup.Children
            .OfType<PathShape>()
            .SelectMany(p => p.SubPaths)
            .Sum(poly => poly.Points.Count);
        Assert.InRange(totalVertices, 1, ToolpathLimits.DefaultMaxFlattenedVertices);
    }

    [Fact]
    public void ImportXml_TextWithManyTspansExceedingLengthLimit_TruncatesAndEmitsWarning()
    {
        var sb = new StringBuilder();
        sb.Append("""<svg xmlns="http://www.w3.org/2000/svg" width="100mm" height="100mm" viewBox="0 0 100 100"><text x="0" y="20" font-size="12">""");
        string chunk = new string('I', 500);
        for (int i = 0; i < 25; i++)
        {
            sb.Append($"<tspan>{chunk}</tspan>");
        }
        sb.Append("</text></svg>");

        var doc = LaserDocument.CreateDefault();
        var sw = Stopwatch.StartNew();
        var result = new SvgImporter().ImportXml(sb.ToString(), "ManyTspans", doc);
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds < 5000, $"Expected long <tspan> SVG import to stay bounded, took {sw.ElapsedMilliseconds} ms.");
        var issue = Assert.Single(result.Issues, i => i.Code == "SVG_TEXT_LIMIT_EXCEEDED");
        Assert.Equal(ImportIssueSeverity.Warning, issue.Severity);
        Assert.Equal(1, issue.Count);
    }

    [Fact]
    public void ImportXml_NonFiniteTextFontSize_FallsBackSafelyAndEmitsWarning()
    {
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="100mm" height="100mm" viewBox="0 0 100 100">
              <text x="1e400" y="20" font-size="1e400">Hello</text>
            </svg>
            """;

        var doc = LaserDocument.CreateDefault();
        var result = new SvgImporter().ImportXml(svg, "NonFiniteFont", doc);

        var issue = Assert.Single(result.Issues, i => i.Code == "SVG_TEXT_LIMIT_EXCEEDED");
        Assert.Equal(ImportIssueSeverity.Warning, issue.Severity);
        Assert.Single(result.RootGroup.Children);
    }
}
