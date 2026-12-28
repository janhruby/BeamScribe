using System;
using System.Diagnostics;
using System.IO;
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

    [Fact]
    public void ImportFile_SelfReferencingBlockCycle_StopsImmediatelyAndEmitsWarning()
    {
        var dxf = new DxfFile();
        dxf.Header.DefaultDrawingUnits = DxfUnits.Millimeters;

        var block = new DxfBlock { Name = "B0" };
        block.Entities.Add(new DxfLine(new DxfPoint(0, 0, 0), new DxfPoint(10, 0, 0)) { Layer = "0" });
        block.Entities.Add(new DxfInsert { Name = "B0", Location = new DxfPoint(1, 0, 0), Layer = "0" });
        block.Entities.Add(new DxfInsert { Name = "B0", Location = new DxfPoint(2, 0, 0), Layer = "0" });
        dxf.Blocks.Add(block);
        dxf.Entities.Add(new DxfInsert { Name = "B0", Location = new DxfPoint(0, 0, 0), Layer = "0" });

        string tempPath = Path.Combine(Path.GetTempPath(), $"beamscribe-cycle-{Guid.NewGuid():N}.dxf");
        try
        {
            dxf.Save(tempPath);

            var doc = LaserDocument.CreateDefault();
            var sw = Stopwatch.StartNew();
            var res = new DxfImporter().ImportFile(tempPath, doc, new ImportOptions { AutoJoinOpenPaths = false });
            sw.Stop();

            int totalPolylines = res.RootGroup.Children.OfType<PathShape>().Sum(s => s.SubPaths.Count);
            Assert.Equal(1, totalPolylines);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"Expected fast completion, took {sw.Elapsed}");

            var cycleIssue = Assert.Single(res.Issues, i => i.Code == "DXF_BLOCK_CYCLE");
            Assert.Equal(ImportIssueSeverity.Warning, cycleIssue.Severity);
            Assert.Equal(2, cycleIssue.Count);
            Assert.DoesNotContain(res.Issues, i => i.Code == "DXF_BLOCK_DEPTH");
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
    public void ImportDxf_IndirectCaseInsensitiveBlockCycle_StopsCycleAndPreservesNonCyclicGeometry()
    {
        var dxf = new DxfFile();
        dxf.Header.DefaultDrawingUnits = DxfUnits.Millimeters;

        var blockA = new DxfBlock { Name = "BlockA" };
        blockA.Entities.Add(new DxfLine(new DxfPoint(0, 0, 0), new DxfPoint(10, 0, 0)) { Layer = "CUT" });
        blockA.Entities.Add(new DxfInsert { Name = "BlockB", Location = new DxfPoint(0, 5, 0), Layer = "CUT" });

        var blockB = new DxfBlock { Name = "BlockB" };
        blockB.Entities.Add(new DxfLine(new DxfPoint(0, 0, 0), new DxfPoint(10, 0, 0)) { Layer = "CUT" });
        blockB.Entities.Add(new DxfInsert { Name = "blocka", Location = new DxfPoint(0, 5, 0), Layer = "CUT" });

        dxf.Blocks.Add(blockA);
        dxf.Blocks.Add(blockB);
        dxf.Entities.Add(new DxfInsert { Name = "BlockA", Location = new DxfPoint(0, 0, 0), Layer = "CUT" });

        var doc = LaserDocument.CreateDefault();
        var res = new DxfImporter().ImportDxf(dxf, "IndirectCycle", doc, new ImportOptions { AutoJoinOpenPaths = false });

        int totalPolylines = res.RootGroup.Children.OfType<PathShape>().Sum(s => s.SubPaths.Count);
        Assert.Equal(2, totalPolylines);

        var cycleIssue = Assert.Single(res.Issues, i => i.Code == "DXF_BLOCK_CYCLE");
        Assert.Equal(ImportIssueSeverity.Warning, cycleIssue.Severity);
        Assert.Equal(1, cycleIssue.Count);
    }

    [Fact]
    public void ImportFile_NonCyclicDagBlockBomb_StopsAtEntityBudgetAndEmitsWarning()
    {
        var dxf = new DxfFile();
        dxf.Header.DefaultDrawingUnits = DxfUnits.Millimeters;

        // 14-level DAG: L0..L13 each insert 4 copies of L(i+1), L14 has 1 DxfLine (4^14 = 268,435,456 leaves)
        for (int level = 0; level < 14; level++)
        {
            var block = new DxfBlock { Name = $"L{level}" };
            for (int copy = 0; copy < 4; copy++)
            {
                block.Entities.Add(new DxfInsert
                {
                    Name = $"L{level + 1}",
                    Location = new DxfPoint(copy * 0.1, 0, 0),
                    Layer = "0"
                });
            }

            dxf.Blocks.Add(block);
        }

        var leaf = new DxfBlock { Name = "L14" };
        leaf.Entities.Add(new DxfLine(new DxfPoint(0, 0, 0), new DxfPoint(10, 0, 0)) { Layer = "0" });
        dxf.Blocks.Add(leaf);
        dxf.Entities.Add(new DxfInsert { Name = "L0", Location = new DxfPoint(0, 0, 0), Layer = "0" });

        string tempPath = Path.Combine(Path.GetTempPath(), $"beamscribe-dag-{Guid.NewGuid():N}.dxf");
        try
        {
            dxf.Save(tempPath);

            var doc = LaserDocument.CreateDefault();
            var sw = Stopwatch.StartNew();
            var res = new DxfImporter().ImportFile(tempPath, doc, new ImportOptions { AutoJoinOpenPaths = false });
            sw.Stop();

            int totalPolylines = res.RootGroup.Children.OfType<PathShape>().Sum(s => s.SubPaths.Count);
            Assert.True(totalPolylines > 0, "Expected partial geometry before entity budget was reached.");
            Assert.True(totalPolylines <= DxfImporter.MaxExpandedEntities, $"Expected <= {DxfImporter.MaxExpandedEntities} polylines, got {totalPolylines}.");
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"Expected fast completion, took {sw.Elapsed}");

            var limitIssue = Assert.Single(res.Issues, i => i.Code == "DXF_ENTITY_LIMIT");
            Assert.Equal(ImportIssueSeverity.Warning, limitIssue.Severity);
            Assert.DoesNotContain(res.Issues, i => i.Code == "DXF_BLOCK_CYCLE");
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
    public void ImportDxf_LegitimateSiblingBlockReuse_ExpandsAllInstancesWithoutWarnings()
    {
        var dxf = new DxfFile();
        dxf.Header.DefaultDrawingUnits = DxfUnits.Millimeters;

        var leafBlock = new DxfBlock { Name = "BoltHole" };
        leafBlock.Entities.Add(new DxfCircle(new DxfPoint(0, 0, 0), 2.5) { Layer = "CUT" });

        var bracketBlock = new DxfBlock { Name = "Bracket" };
        bracketBlock.Entities.Add(new DxfInsert { Name = "BoltHole", Location = new DxfPoint(0, 0, 0), Layer = "CUT" });
        bracketBlock.Entities.Add(new DxfInsert { Name = "BoltHole", Location = new DxfPoint(20, 0, 0), Layer = "CUT" });

        dxf.Blocks.Add(leafBlock);
        dxf.Blocks.Add(bracketBlock);

        // Insert 3 sibling Bracket instances (each containing 2 sibling BoltHole instances) = 6 circles total
        dxf.Entities.Add(new DxfInsert { Name = "Bracket", Location = new DxfPoint(0, 0, 0), Layer = "CUT" });
        dxf.Entities.Add(new DxfInsert { Name = "Bracket", Location = new DxfPoint(0, 15, 0), Layer = "CUT" });
        dxf.Entities.Add(new DxfInsert { Name = "Bracket", Location = new DxfPoint(0, 30, 0), Layer = "CUT" });

        var doc = LaserDocument.CreateDefault();
        var res = new DxfImporter().ImportDxf(dxf, "Siblings", doc, new ImportOptions
        {
            AutoJoinOpenPaths = false,
            PlaceAtOriginMm = Point2D.Zero
        });

        int totalPolylines = res.RootGroup.Children.OfType<PathShape>().Sum(s => s.SubPaths.Count);
        Assert.Equal(6, totalPolylines);
        Assert.DoesNotContain(res.Issues, i => i.Code == "DXF_BLOCK_CYCLE");
        Assert.DoesNotContain(res.Issues, i => i.Code == "DXF_ENTITY_LIMIT");
        Assert.DoesNotContain(res.Issues, i => i.Code == "DXF_VERTEX_LIMIT");
        Assert.DoesNotContain(res.Issues, i => i.Code == "DXF_BLOCK_DEPTH");
    }

    [Fact]
    public void ImportFile_NonCyclicDagBulgePolylineBomb_StopsAtVertexBudgetAndEmitsWarning()
    {
        var dxf = new DxfFile();
        dxf.Header.Version = DxfAcadVersion.R2000;
        dxf.Header.DefaultDrawingUnits = DxfUnits.Millimeters;

        // 40-vertex closed bulge LWPOLYLINE (radius 2,000 mm, Bulge = 1.0) in leaf block B0
        const int vertexCount = 40;
        const double radius = 2000.0;
        var vertices = Enumerable.Range(0, vertexCount)
            .Select(i =>
            {
                double angle = 2.0 * Math.PI * i / vertexCount;
                return new DxfLwPolylineVertex
                {
                    X = radius * Math.Cos(angle),
                    Y = radius * Math.Sin(angle),
                    Bulge = 1.0
                };
            })
            .ToArray();

        var leafBlock = new DxfBlock { Name = "B0" };
        leafBlock.Entities.Add(new DxfLwPolyline(vertices) { IsClosed = true, Layer = "0" });
        dxf.Blocks.Add(leafBlock);

        // 4-level DAG: B1 -> 10x B0, B2 -> 10x B1, B3 -> 10x B2, modelspace -> 5x B3 (5,000 leaf expansions)
        for (int level = 1; level <= 3; level++)
        {
            var block = new DxfBlock { Name = $"B{level}" };
            for (int copy = 0; copy < 10; copy++)
            {
                block.Entities.Add(new DxfInsert
                {
                    Name = $"B{level - 1}",
                    Location = new DxfPoint(copy * 1.0, 0, 0),
                    Layer = "0"
                });
            }

            dxf.Blocks.Add(block);
        }

        for (int copy = 0; copy < 5; copy++)
        {
            dxf.Entities.Add(new DxfInsert
            {
                Name = "B3",
                Location = new DxfPoint(0, copy * 1.0, 0),
                Layer = "0"
            });
        }

        string tempPath = Path.Combine(Path.GetTempPath(), $"beamscribe-vertex-dag-{Guid.NewGuid():N}.dxf");
        try
        {
            dxf.Save(tempPath);

            var doc = LaserDocument.CreateDefault();
            var sw = Stopwatch.StartNew();
            var res = new DxfImporter().ImportFile(tempPath, doc, new ImportOptions
            {
                AutoJoinOpenPaths = false,
                CurveToleranceMm = 0.05
            });
            sw.Stop();

            var polylines = res.RootGroup.Children.OfType<PathShape>().SelectMany(s => s.SubPaths).ToList();
            long totalVertices = polylines.Sum(p => (long)p.Points.Count);

            Assert.True(polylines.Count > 0, "Expected partial geometry before vertex budget was reached.");
            Assert.All(polylines, p =>
            {
                Assert.True(p.IsClosed);
                Assert.True(p.Points.Count >= 3);
            });
            Assert.True(totalVertices <= DxfImporter.MaxTotalVertices, $"Expected <= {DxfImporter.MaxTotalVertices} vertices, got {totalVertices}.");
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"Expected fast completion, took {sw.Elapsed}");

            var limitIssue = Assert.Single(res.Issues, i => i.Code == "DXF_VERTEX_LIMIT");
            Assert.Equal(ImportIssueSeverity.Warning, limitIssue.Severity);
            Assert.DoesNotContain(res.Issues, i => i.Code == "DXF_ENTITY_LIMIT");
            Assert.DoesNotContain(res.Issues, i => i.Code == "DXF_BLOCK_CYCLE");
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
    public void ImportDxf_SingleOversizedBulgeLwPolyline_StopsDuringTessellationAndPreservesPriorGeometry()
    {
        var dxf = new DxfFile();
        dxf.Header.DefaultDrawingUnits = DxfUnits.Millimeters;

        // Valid prior geometry that should remain intact after the oversized polyline hits the vertex budget
        dxf.Entities.Add(new DxfLine(new DxfPoint(0, 0, 0), new DxfPoint(25, 0, 0)) { Layer = "CUT" });

        // Single LWPOLYLINE with 10,000 large-chord bulge segments (radius ~1,000 mm -> 128 steps each -> ~1,280,000 vertices)
        const int vertexCount = 10_000;
        var vertices = Enumerable.Range(0, vertexCount)
            .Select(i => new DxfLwPolylineVertex
            {
                X = i * 50.0,
                Y = (i % 2) * 2000.0,
                Bulge = 1.0
            })
            .ToArray();
        dxf.Entities.Add(new DxfLwPolyline(vertices) { IsClosed = false, Layer = "CUT" });

        var doc = LaserDocument.CreateDefault();
        var sw = Stopwatch.StartNew();
        var res = new DxfImporter().ImportDxf(dxf, "OversizedBulge", doc, new ImportOptions
        {
            AutoJoinOpenPaths = false,
            CurveToleranceMm = 0.05
        });
        sw.Stop();

        var polylines = res.RootGroup.Children.OfType<PathShape>().SelectMany(s => s.SubPaths).ToList();
        long totalVertices = polylines.Sum(p => (long)p.Points.Count);

        var preservedLine = Assert.Single(polylines);
        Assert.False(preservedLine.IsClosed);
        Assert.Equal(2, preservedLine.Points.Count);
        Assert.True(totalVertices <= DxfImporter.MaxTotalVertices);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"Expected fast completion, took {sw.Elapsed}");

        var limitIssue = Assert.Single(res.Issues, i => i.Code == "DXF_VERTEX_LIMIT");
        Assert.Equal(ImportIssueSeverity.Warning, limitIssue.Severity);
        Assert.DoesNotContain(res.Issues, i => i.Code == "DXF_ENTITY_LIMIT");
    }

    [Fact]
    public void ImportStream_ExceedingMaxDxfFileBytes_ReturnsParseError()
    {
        var doc = LaserDocument.CreateDefault();
        var importer = new DxfImporter();

        using (var oversizedSeekable = new OversizedStubStream(canSeek: true, length: DxfImporter.MaxDxfFileBytes + 1))
        {
            var res = importer.ImportStream(oversizedSeekable, "TooLargeSeekable", doc);
            Assert.False(res.HasGeometry);
            var err = Assert.Single(res.Issues, i => i.Code == "DXF_PARSE_ERROR");
            Assert.Equal(ImportIssueSeverity.Error, err.Severity);
            Assert.Contains("maximum supported size", err.Details, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("100 MB", err.Details, StringComparison.OrdinalIgnoreCase);
        }

        const long testMaxBytes = 64L * 1024;
        using (var oversizedNonSeekable = new OversizedStubStream(canSeek: false, length: testMaxBytes + 1024))
        {
            var res = importer.ImportStream(oversizedNonSeekable, "TooLargeStream", doc, options: null, maxFileBytes: testMaxBytes);
            Assert.False(res.HasGeometry);
            var err = Assert.Single(res.Issues, i => i.Code == "DXF_PARSE_ERROR");
            Assert.Equal(ImportIssueSeverity.Error, err.Severity);
            Assert.Contains("maximum supported size", err.Details, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ImportDxf_Spline_TessellatesControlPointsHandlesFallbacksAndSkipsDegenerate()
    {
        var dxf = new DxfFile();
        dxf.Header.DefaultDrawingUnits = DxfUnits.Millimeters;

        // 1. Valid cubic B-spline with 4 control points and matching clamped knot vector (count = 4 + 3 + 1 = 8)
        var validSpline = new DxfSpline
        {
            DegreeOfCurve = 3,
            IsClosed = false,
            Layer = "VALID"
        };
        validSpline.ControlPoints.Add(new DxfControlPoint(new DxfPoint(0, 0, 0)));
        validSpline.ControlPoints.Add(new DxfControlPoint(new DxfPoint(10, 20, 0)));
        validSpline.ControlPoints.Add(new DxfControlPoint(new DxfPoint(30, 20, 0)));
        validSpline.ControlPoints.Add(new DxfControlPoint(new DxfPoint(40, 0, 0)));
        foreach (double knot in new[] { 0.0, 0.0, 0.0, 0.0, 1.0, 1.0, 1.0, 1.0 })
        {
            validSpline.KnotValues.Add(knot);
        }
        dxf.Entities.Add(validSpline);

        // 2. Spline with missing knot vector -> triggers fallback knot generation
        var fallbackKnotSpline = new DxfSpline
        {
            DegreeOfCurve = 2,
            IsClosed = false,
            Layer = "FALLBACK_KNOTS"
        };
        fallbackKnotSpline.ControlPoints.Add(new DxfControlPoint(new DxfPoint(0, 30, 0)));
        fallbackKnotSpline.ControlPoints.Add(new DxfControlPoint(new DxfPoint(15, 45, 0)));
        fallbackKnotSpline.ControlPoints.Add(new DxfControlPoint(new DxfPoint(30, 30, 0)));
        dxf.Entities.Add(fallbackKnotSpline);

        // 3. Spline with fewer than 2 control points but >= 2 fit points -> falls back to fit points
        var fitPointSpline = new DxfSpline
        {
            DegreeOfCurve = 3,
            IsClosed = false,
            Layer = "FALLBACK_FIT"
        };
        fitPointSpline.FitPoints.Add(new DxfPoint(0, 60, 0));
        fitPointSpline.FitPoints.Add(new DxfPoint(15, 70, 0));
        fitPointSpline.FitPoints.Add(new DxfPoint(30, 60, 0));
        dxf.Entities.Add(fitPointSpline);

        // 4. Degenerate spline with < 2 finite control points and < 2 finite fit points -> skipped
        var degenerateSpline = new DxfSpline
        {
            DegreeOfCurve = 3,
            IsClosed = false,
            Layer = "DEGENERATE"
        };
        degenerateSpline.ControlPoints.Add(new DxfControlPoint(new DxfPoint(5, 5, 0)));
        dxf.Entities.Add(degenerateSpline);

        var doc = LaserDocument.CreateDefault();
        var res = new DxfImporter().ImportDxf(dxf, "Splines", doc, new ImportOptions
        {
            AutoMapLayers = true,
            AutoJoinOpenPaths = false,
            PlaceAtOriginMm = Point2D.Zero
        });

        var validLayer = Assert.Single(doc.Layers, l => l.Name == "VALID");
        var validShape = Assert.Single(res.RootGroup.Children.OfType<PathShape>(), s => s.LayerId == validLayer.Id);
        var validPoly = Assert.Single(validShape.SubPaths);
        Assert.False(validPoly.IsClosed);
        Assert.Equal(49, validPoly.Points.Count); // Math.Clamp(4 * 12, 24, 512) + 1

        var fallbackKnotLayer = Assert.Single(doc.Layers, l => l.Name == "FALLBACK_KNOTS");
        var fallbackKnotShape = Assert.Single(res.RootGroup.Children.OfType<PathShape>(), s => s.LayerId == fallbackKnotLayer.Id);
        var fallbackKnotPoly = Assert.Single(fallbackKnotShape.SubPaths);
        Assert.Equal(37, fallbackKnotPoly.Points.Count); // Math.Clamp(3 * 12, 24, 512) + 1

        var fitLayer = Assert.Single(doc.Layers, l => l.Name == "FALLBACK_FIT");
        var fitShape = Assert.Single(res.RootGroup.Children.OfType<PathShape>(), s => s.LayerId == fitLayer.Id);
        var fitPoly = Assert.Single(fitShape.SubPaths);
        Assert.Equal(3, fitPoly.Points.Count);

        Assert.DoesNotContain(doc.Layers, l => l.Name == "DEGENERATE");

        var fallbackIssue = Assert.Single(res.Issues, i => i.Code == "DXF_SPLINE_FALLBACK");
        Assert.Equal(ImportIssueSeverity.Warning, fallbackIssue.Severity);
        Assert.Equal(2, fallbackIssue.Count);

        var degenerateIssue = Assert.Single(res.Issues, i => i.Code == "DEGENERATE_GEOMETRY");
        Assert.Equal(ImportIssueSeverity.Warning, degenerateIssue.Severity);
        Assert.Equal(1, degenerateIssue.Count);
    }

    private sealed class OversizedStubStream(bool canSeek, long length) : Stream
    {
        private readonly bool _canSeek = canSeek;
        private readonly long _length = length;
        private long _position;

        public override bool CanRead => true;
        public override bool CanSeek => _canSeek;
        public override bool CanWrite => false;
        public override long Length => _canSeek ? _length : throw new NotSupportedException();
        public override long Position
        {
            get => _position;
            set => _position = value;
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            long remaining = _length - _position;
            if (remaining <= 0)
            {
                return 0;
            }

            int toRead = (int)Math.Min(count, remaining);
            Array.Fill(buffer, (byte)' ', offset, toRead);
            _position += toRead;
            return toRead;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
