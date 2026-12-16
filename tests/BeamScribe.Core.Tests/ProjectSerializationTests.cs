using System;
using System.IO;
using System.Linq;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using Xunit;

namespace BeamScribe.Core.Tests;

public class ProjectSerializationTests
{
    [Fact]
    public void LaserDocument_RoundTripJson_PreservesAllShapeTypesAndLayers()
    {
        var doc = LaserDocument.CreateDefault();
        Assert.Single(doc.Layers);
        doc.OriginMode = OriginMode.UserOrigin;
        doc.JobAnchor = AnchorPoint.Center;
        var layerId = doc.Layers[0].Id;
        var secondLayer = new LaserLayer
        {
            Name = "01 - Engrave",
            ColorHex = "#2563EB",
            Order = 1
        };
        doc.Layers.Add(secondLayer);

        doc.Shapes.Add(new LineShape { LayerId = layerId, X1 = 0, Y1 = 0, X2 = 25, Y2 = 15 });
        doc.Shapes.Add(new RectangleShape { LayerId = layerId, LocalWidth = 40, LocalHeight = 30, CornerRadius = 5 });
        doc.Shapes.Add(new EllipseShape { LayerId = layerId, LocalWidth = 20, LocalHeight = 20 });
        doc.Shapes.Add(new TextShape { LayerId = layerId, Text = "Hello", FontSizeMm = 14, IsBold = true });
        doc.Shapes.Add(new GroupShape
        {
            LayerId = layerId,
            Children =
            {
                new PathShape
                {
                    LayerId = secondLayer.Id,
                    SubPaths = { new Polyline2D(new[] { new Point2D(0, 0), new Point2D(10, 0), new Point2D(10, 10) }, true) }
                }
            }
        });

        string json = doc.SerializeToJson();
        var loaded = LaserDocument.DeserializeFromJson(json);

        Assert.Equal(OriginMode.UserOrigin, loaded.OriginMode);
        Assert.Equal(AnchorPoint.Center, loaded.JobAnchor);
        Assert.Equal(2, loaded.Layers.Count);
        Assert.Equal(5, loaded.Shapes.Count);

        var rect = Assert.IsType<RectangleShape>(loaded.Shapes[1]);
        Assert.Equal(5, rect.CornerRadius);
        var text = Assert.IsType<TextShape>(loaded.Shapes[3]);
        Assert.Equal("Hello", text.Text);
        Assert.True(text.IsBold);
        var grp = Assert.IsType<GroupShape>(loaded.Shapes[4]);
        Assert.Single(grp.Children);
    }

    [Fact]
    public void JsonStore_SeedsDefaultsAndPersistsProfilesAndPresets()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new JsonStore(tempDir);
            var profiles = store.LoadMachineProfiles();
            var presets = store.LoadCuttingPresets();
            var settings = store.LoadSettings();

            Assert.NotEmpty(profiles);
            Assert.NotEmpty(presets);
            Assert.Equal(400, profiles[0].WorkAreaWidthMm);
            Assert.True(File.Exists(store.MachineProfilesPath));
            Assert.True(File.Exists(store.CuttingPresetsPath));
            Assert.True(File.Exists(store.AppSettingsPath));

            presets.Add(new CuttingPreset { Name = "Custom Acrylic", Material = "Acrylic", SpeedMmPerMin = 300, PowerPercent = 90 });
            store.SaveCuttingPresets(presets);

            var reloaded = new JsonStore(tempDir).LoadCuttingPresets();
            Assert.Contains(reloaded, p => p.Name == "Custom Acrylic");
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void JsonStore_BacksUpCorruptFileAndRecordsWarning()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new JsonStore(tempDir);
            File.WriteAllText(store.CuttingPresetsPath, "{ invalid json !!!");

            var presets = store.LoadCuttingPresets();

            Assert.NotEmpty(presets);
            Assert.Single(store.LoadWarnings);
            var backups = Directory.GetFiles(tempDir, "cutting_presets.json.corrupt.*.bak");
            Assert.Single(backups);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
