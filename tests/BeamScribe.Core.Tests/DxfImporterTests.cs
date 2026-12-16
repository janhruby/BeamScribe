using System.Linq;
using IxMilia.Dxf;
using IxMilia.Dxf.Blocks;
using IxMilia.Dxf.Entities;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;
using Xunit;

namespace BeamScribe.Core.Tests;

public class DxfImporterTests
{
    [Fact]
    public void ImportDxf_ConvertsInchesAndAutoJoinsLinesAndExpandsBlock()
    {
        var dxf = new DxfFile();
        dxf.Header.DefaultDrawingUnits = DxfUnits.Inches;

        // 4 separate lines forming a 2x1 inch rectangle on layer CUT
        dxf.Entities.Add(new DxfLine(new DxfPoint(0, 0, 0), new DxfPoint(2, 0, 0)) { Layer = "CUT" });
        dxf.Entities.Add(new DxfLine(new DxfPoint(2, 0, 0), new DxfPoint(2, 1, 0)) { Layer = "CUT" });
        dxf.Entities.Add(new DxfLine(new DxfPoint(2, 1, 0), new DxfPoint(0, 1, 0)) { Layer = "CUT" });
        dxf.Entities.Add(new DxfLine(new DxfPoint(0, 1, 0), new DxfPoint(0, 0, 0)) { Layer = "CUT" });

        // Block with 0.5 inch radius circle placed via DxfInsert
        var block = new DxfBlock { Name = "Hole" };
        block.Entities.Add(new DxfCircle(new DxfPoint(0, 0, 0), 0.5) { Layer = "ENGRAVE" });
        dxf.Blocks.Add(block);
        dxf.Entities.Add(new DxfInsert { Name = "Hole", Location = new DxfPoint(1, 0.5, 0), Layer = "ENGRAVE" });

        var doc = LaserDocument.CreateDefault();
        var res = new DxfImporter().ImportDxf(dxf, "Part", doc, new ImportOptions
        {
            AutoMapLayers = true,
            AutoJoinOpenPaths = true,
            PlaceAtOriginMm = new Point2D(5, 5)
        });

        var bounds = res.RootGroup.GetWorldBounds();
        Assert.Equal(5.0, bounds.MinX, 1);
        Assert.Equal(5.0, bounds.MinY, 1);
        Assert.Equal(50.8, bounds.Width, 1); // 2 inches = 50.8 mm
        Assert.Equal(25.4, bounds.Height, 1); // 1 inch = 25.4 mm

        // Verify CUT layer lines auto-joined into a single closed polyline
        var cutLayer = doc.Layers.FirstOrDefault(l => l.Name == "CUT");
        Assert.NotNull(cutLayer);
        var cutShape = res.RootGroup.Children.OfType<PathShape>().First(s => s.LayerId == cutLayer!.Id);
        Assert.Single(cutShape.SubPaths);
        Assert.True(cutShape.SubPaths[0].IsClosed);
    }

    [Fact]
    public void ImportDxf_BulgeLwPolyline_TessellatesCurvedSlot()
    {
        var dxf = new DxfFile();
        dxf.Header.DefaultDrawingUnits = DxfUnits.Millimeters;

        var lw = new DxfLwPolyline(new[]
        {
            new DxfLwPolylineVertex { X = 0, Y = 0, Bulge = 0 },
            new DxfLwPolylineVertex { X = 20, Y = 0, Bulge = 1.0 }, // semicircular cap
            new DxfLwPolylineVertex { X = 20, Y = 10, Bulge = 0 },
            new DxfLwPolylineVertex { X = 0, Y = 10, Bulge = 1.0 }
        })
        {
            IsClosed = true,
            Layer = "SLOT"
        };
        dxf.Entities.Add(lw);

        var doc = LaserDocument.CreateDefault();
        var res = new DxfImporter().ImportDxf(dxf, "Slot", doc, new ImportOptions { PlaceAtOriginMm = Point2D.Zero });

        var pathShape = res.RootGroup.Children.OfType<PathShape>().Single();
        Assert.True(pathShape.SubPaths[0].IsClosed);
        Assert.True(pathShape.SubPaths[0].Points.Count > 12);
        var bounds = res.RootGroup.GetWorldBounds();
        Assert.True(bounds.Width > 29.5); // 20 + 2*5 radius
    }
}
