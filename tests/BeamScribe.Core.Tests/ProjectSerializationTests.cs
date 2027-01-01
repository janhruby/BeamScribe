using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;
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
        using (var jsonDoc = JsonDocument.Parse(json))
        {
            var shapes = jsonDoc.RootElement.GetProperty("Shapes");
            Assert.Equal("rect", shapes[1].GetProperty("$type").GetString());
            Assert.Equal("ellipse", shapes[2].GetProperty("$type").GetString());
        }

        var loaded = LaserDocument.DeserializeFromJson(json);

        Assert.Equal(OriginMode.UserOrigin, loaded.OriginMode);
        Assert.Equal(AnchorPoint.Center, loaded.JobAnchor);
        Assert.Equal(2, loaded.Layers.Count);
        Assert.Equal(5, loaded.Shapes.Count);

        var rect = Assert.IsType<RectangleShape>(loaded.Shapes[1]);
        Assert.Equal(40, rect.LocalWidth);
        Assert.Equal(30, rect.LocalHeight);
        Assert.Equal(5, rect.CornerRadius);
        var ellipse = Assert.IsType<EllipseShape>(loaded.Shapes[2]);
        Assert.Equal(20, ellipse.LocalWidth);
        Assert.Equal(20, ellipse.LocalHeight);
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

    [Theory]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
    public void JsonStore_BacksUpCorruptFile_UsesInvariantGregorianTimestampAcrossLocales(string cultureName)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeTest_" + Guid.NewGuid().ToString("N"));
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            var store = new JsonStore(tempDir);
            File.WriteAllText(store.CuttingPresetsPath, "{ invalid json !!!");

            DateTime before = DateTime.Now;
            var presets = store.LoadCuttingPresets();
            DateTime after = DateTime.Now;

            Assert.NotEmpty(presets);
            var backupPath = Assert.Single(Directory.GetFiles(tempDir, "cutting_presets.json.corrupt.*.bak"));
            string fileName = Path.GetFileName(backupPath);
            const string prefix = "cutting_presets.json.corrupt.";
            const string suffix = ".bak";
            string stamp = fileName[prefix.Length..^suffix.Length];

            Assert.Equal(14, stamp.Length);
            Assert.All(stamp, c => Assert.True(char.IsAsciiDigit(c)));

            int year = int.Parse(stamp[..4], CultureInfo.InvariantCulture);
            Assert.InRange(year, before.Year, after.Year);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void MachineProfile_SerializesGrblCommunicationOptions_AndLegacyJsonUsesSafeDefaults()
    {
        var options = new JsonSerializerOptions
        {
            Converters = { new JsonStringEnumConverter() }
        };

        var profile = new MachineProfile
        {
            Name = "Custom GRBL",
            StreamingMode = GrblStreamingMode.Buffered,
            RxBufferSizeBytes = 96,
            StatusPollIntervalMs = 400,
            PollStatusDuringJob = false,
            DtrEnable = false,
            RtsEnable = false,
            UseCrLfLineEndings = true,
            CommandAckTimeoutSeconds = 30,
            UseCompactGCode = false,
            HomeBeforeStart = false,
            AutoConnectOnStartup = false
        };

        string json = JsonSerializer.Serialize(profile, options);
        var roundTripped = JsonSerializer.Deserialize<MachineProfile>(json, options);

        Assert.NotNull(roundTripped);
        Assert.Equal(GrblStreamingMode.Buffered, roundTripped.StreamingMode);
        Assert.Equal(96, roundTripped.RxBufferSizeBytes);
        Assert.Equal(400, roundTripped.StatusPollIntervalMs);
        Assert.False(roundTripped.PollStatusDuringJob);
        Assert.False(roundTripped.DtrEnable);
        Assert.False(roundTripped.RtsEnable);
        Assert.True(roundTripped.UseCrLfLineEndings);
        Assert.Equal(30, roundTripped.CommandAckTimeoutSeconds);
        Assert.False(roundTripped.UseCompactGCode);
        Assert.False(roundTripped.HomeBeforeStart);
        Assert.False(roundTripped.AutoConnectOnStartup);

        const string legacyJson = """{"Name":"Legacy","WorkAreaWidthMm":300,"WorkAreaHeightMm":300,"ReturnToOriginOnFinish":true}""";
        var legacy = JsonSerializer.Deserialize<MachineProfile>(legacyJson, options);

        Assert.NotNull(legacy);
        Assert.Equal(GrblStreamingMode.Synchronous, legacy.StreamingMode);
        Assert.Equal(64, legacy.RxBufferSizeBytes);
        Assert.Equal(250, legacy.StatusPollIntervalMs);
        Assert.True(legacy.PollStatusDuringJob);
        Assert.True(legacy.DtrEnable);
        Assert.True(legacy.RtsEnable);
        Assert.False(legacy.UseCrLfLineEndings);
        Assert.Equal(60, legacy.CommandAckTimeoutSeconds);
        Assert.True(legacy.UseCompactGCode);
        Assert.True(legacy.HomeBeforeStart);
        Assert.True(legacy.AutoConnectOnStartup);
        Assert.Equal(MachineProfileLimits.DefaultJobStartGCode, legacy.JobStartGCode);
        Assert.Equal(MachineProfileLimits.DefaultJobEndGCode, legacy.JobEndGCode);
    }

    [Fact]
    public void MachineProfile_JobStartAndEndGCode_DefaultsRoundTripCloneAndSanitize()
    {
        var options = new JsonSerializerOptions
        {
            Converters = { new JsonStringEnumConverter() }
        };

        var defaultProfile = Assert.Single(JsonStore.CreateDefaultMachineProfiles());
        Assert.Equal(MachineProfileLimits.DefaultJobStartGCode, defaultProfile.JobStartGCode);
        Assert.Equal(MachineProfileLimits.DefaultJobEndGCode, defaultProfile.JobEndGCode);

        var custom = new MachineProfile
        {
            Name = "Custom GCode",
            JobStartGCode = "G21\nM8",
            JobEndGCode = "M9\nM2"
        };
        var cloned = custom.Clone();
        Assert.Equal("G21\nM8", cloned.JobStartGCode);
        Assert.Equal("M9\nM2", cloned.JobEndGCode);

        string customJson = JsonSerializer.Serialize(custom, options);
        var roundTripped = JsonSerializer.Deserialize<MachineProfile>(customJson, options);
        Assert.NotNull(roundTripped);
        Assert.Equal("G21\nM8", roundTripped.JobStartGCode);
        Assert.Equal("M9\nM2", roundTripped.JobEndGCode);

        var cleared = new MachineProfile { JobStartGCode = "", JobEndGCode = "" };
        string clearedJson = JsonSerializer.Serialize(cleared, options);
        var clearedRoundTrip = MachineProfileLimits.Sanitize(JsonSerializer.Deserialize<MachineProfile>(clearedJson, options)!);
        Assert.Equal("", clearedRoundTrip.JobStartGCode);
        Assert.Equal("", clearedRoundTrip.JobEndGCode);

        const string nullGCodeJson = """{"Name":"NullGCode","JobStartGCode":null,"JobEndGCode":null}""";
        var nullSanitized = MachineProfileLimits.Sanitize(JsonSerializer.Deserialize<MachineProfile>(nullGCodeJson, options)!);
        Assert.Equal(MachineProfileLimits.DefaultJobStartGCode, nullSanitized.JobStartGCode);
        Assert.Equal(MachineProfileLimits.DefaultJobEndGCode, nullSanitized.JobEndGCode);

        var crlfProfile = new MachineProfile
        {
            JobStartGCode = "G21\r\nM8\rM5\0",
            JobEndGCode = "M9\r\nM2"
        };
        MachineProfileLimits.Sanitize(crlfProfile);
        Assert.Equal("G21\nM8\nM5", crlfProfile.JobStartGCode);
        Assert.Equal("M9\nM2", crlfProfile.JobEndGCode);
    }

    [Fact]
    public void MachineProfile_Webhooks_And_AirAssistMode_RoundTripCloneAndSanitize()
    {
        var options = new JsonSerializerOptions
        {
            Converters = { new JsonStringEnumConverter() }
        };

        var profile = new MachineProfile
        {
            Name = "Webhook Laser",
            EnableJobWebhooks = true,
            JobWebhookUrl = "  http://homeassistant.local:8123/api/webhook/beam_{event}\r\n ",
            JobWebhookTimeoutSeconds = 999,
            AbortJobOnStartWebhookFailure = false
        };
        var cloned = profile.Clone();
        Assert.True(cloned.EnableJobWebhooks);
        Assert.Equal(profile.JobWebhookUrl, cloned.JobWebhookUrl);
        Assert.Equal(999, cloned.JobWebhookTimeoutSeconds);
        Assert.False(cloned.AbortJobOnStartWebhookFailure);

        var roundTripped = MachineProfileLimits.Sanitize(
            JsonSerializer.Deserialize<MachineProfile>(JsonSerializer.Serialize(profile, options), options)!);
        Assert.True(roundTripped.EnableJobWebhooks);
        Assert.Equal("http://homeassistant.local:8123/api/webhook/beam_{event}", roundTripped.JobWebhookUrl);
        Assert.Equal(MachineProfileLimits.MaxWebhookTimeoutSeconds, roundTripped.JobWebhookTimeoutSeconds);
        Assert.False(roundTripped.AbortJobOnStartWebhookFailure);

        const string legacyProfileJson = """{"Name":"Legacy"}""";
        var legacy = MachineProfileLimits.Sanitize(JsonSerializer.Deserialize<MachineProfile>(legacyProfileJson, options)!);
        Assert.False(legacy.EnableJobWebhooks);
        Assert.Equal(string.Empty, legacy.JobWebhookUrl);
        Assert.Equal(MachineProfileLimits.DefaultWebhookTimeoutSeconds, legacy.JobWebhookTimeoutSeconds);
        Assert.True(legacy.AbortJobOnStartWebhookFailure);

        var layer = new LaserLayer { AirAssistMode = AirAssistMode.M7AndM8 };
        Assert.Equal(AirAssistMode.M7AndM8, layer.Clone().AirAssistMode);

        var preset = CuttingPreset.FromLayer(layer, "Cut", "Wood", 3.0);
        Assert.Equal(AirAssistMode.M7AndM8, preset.AirAssistMode);
        Assert.Equal(AirAssistMode.M7AndM8, preset.Clone().AirAssistMode);

        var targetLayer = new LaserLayer();
        preset.ApplyTo(targetLayer);
        Assert.Equal(AirAssistMode.M7AndM8, targetLayer.AirAssistMode);

        var badPreset = new CuttingPreset { AirAssistMode = (AirAssistMode)99 };
        MachineProfileLimits.Sanitize(badPreset);
        Assert.Equal(AirAssistMode.Off, badPreset.AirAssistMode);
    }

    [Fact]
    public void AppSettings_CheckForUpdatesOnStartup_DefaultsTrueAndRoundTrips()
    {
        var options = new JsonSerializerOptions
        {
            Converters = { new JsonStringEnumConverter() }
        };

        const string legacyJson = """{"GridSpacingMm":10.0}""";
        var legacy = JsonSerializer.Deserialize<AppSettings>(legacyJson, options);
        Assert.NotNull(legacy);
        Assert.True(legacy.CheckForUpdatesOnStartup);

        var disabled = new AppSettings { CheckForUpdatesOnStartup = false };
        string json = JsonSerializer.Serialize(disabled, options);
        var roundTripped = JsonSerializer.Deserialize<AppSettings>(json, options);
        Assert.NotNull(roundTripped);
        Assert.False(roundTripped.CheckForUpdatesOnStartup);
    }

    [Fact]
    public void JsonStore_LegacyJsonWithRemovedRecentFilesAndDefaultOverscanMm_LoadsCleanlyAndOmitsKeysOnSave()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new JsonStore(tempDir);

            File.WriteAllText(store.AppSettingsPath, """
                {
                  "LastComPort": "COM7",
                  "GridSpacingMm": 5.0,
                  "CheckForUpdatesOnStartup": false,
                  "RecentFiles": ["C:\\Projects\\sample.bscribe", "D:\\Designs\\box.bscribe"]
                }
                """);

            File.WriteAllText(store.MachineProfilesPath, """
                [
                  {
                    "Name": "Legacy Machine",
                    "WorkAreaWidthMm": 350,
                    "WorkAreaHeightMm": 250,
                    "DefaultOverscanMm": 4.0
                  }
                ]
                """);

            var settings = store.LoadSettings();
            var profiles = store.LoadMachineProfiles();
            var importedProfiles = JsonStore.ImportMachineProfiles(store.MachineProfilesPath);

            Assert.Empty(store.LoadWarnings);
            Assert.Empty(Directory.GetFiles(tempDir, "*.corrupt.*.bak"));

            Assert.Equal("COM7", settings.LastComPort);
            Assert.Equal(5.0, settings.GridSpacingMm);
            Assert.False(settings.CheckForUpdatesOnStartup);

            var profile = Assert.Single(profiles);
            Assert.Equal("Legacy Machine", profile.Name);
            Assert.Equal(350, profile.WorkAreaWidthMm);
            Assert.Equal(250, profile.WorkAreaHeightMm);

            var importedProfile = Assert.Single(importedProfiles);
            Assert.Equal("Legacy Machine", importedProfile.Name);
            Assert.Equal(350, importedProfile.WorkAreaWidthMm);

            store.SaveSettings(settings);
            store.SaveMachineProfiles(profiles);

            string exportPath = Path.Combine(tempDir, "exported_profiles.json");
            JsonStore.ExportMachineProfiles(exportPath, profiles);

            using (var settingsDoc = JsonDocument.Parse(File.ReadAllText(store.AppSettingsPath)))
            {
                Assert.False(settingsDoc.RootElement.TryGetProperty("RecentFiles", out _));
                Assert.Equal("COM7", settingsDoc.RootElement.GetProperty("LastComPort").GetString());
            }

            using (var profilesDoc = JsonDocument.Parse(File.ReadAllText(store.MachineProfilesPath)))
            {
                var firstProfile = profilesDoc.RootElement[0];
                Assert.False(firstProfile.TryGetProperty("DefaultOverscanMm", out _));
                Assert.Equal("Legacy Machine", firstProfile.GetProperty("Name").GetString());
            }

            using (var exportedDoc = JsonDocument.Parse(File.ReadAllText(exportPath)))
            {
                Assert.False(exportedDoc.RootElement[0].TryGetProperty("DefaultOverscanMm", out _));
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void LaserDocumentAndPreset_DashedMode_RoundTripsAndLegacyJsonUsesDefaults()
    {
        var doc = LaserDocument.CreateDefault();
        var layer = doc.Layers[0];
        layer.Mode = LaserOperationMode.Dashed;
        layer.DashLengthMm = 4.5;
        layer.DashGapMm = 1.5;

        string json = doc.SerializeToJson();
        var loaded = LaserDocument.DeserializeFromJson(json);

        Assert.Equal(LaserOperationMode.Dashed, loaded.Layers[0].Mode);
        Assert.Equal(4.5, loaded.Layers[0].DashLengthMm);
        Assert.Equal(1.5, loaded.Layers[0].DashGapMm);

        var options = new JsonSerializerOptions
        {
            Converters = { new JsonStringEnumConverter() }
        };
        const string legacyLayerJson = """{"Name":"Legacy","Mode":"Line","SpeedMmPerMin":500,"PowerPercent":80,"Passes":1}""";
        var legacyLayer = JsonSerializer.Deserialize<LaserLayer>(legacyLayerJson, options);
        Assert.NotNull(legacyLayer);
        Assert.Equal(3.0, legacyLayer.DashLengthMm);
        Assert.Equal(2.0, legacyLayer.DashGapMm);

        var preset = CuttingPreset.FromLayer(layer, "Perforation", "Cardboard", 2.0);
        var cloned = preset.Clone();
        Assert.Equal(LaserOperationMode.Dashed, cloned.Mode);
        Assert.Equal(4.5, cloned.DashLengthMm);
        Assert.Equal(1.5, cloned.DashGapMm);

        var target = new LaserLayer();
        cloned.ApplyTo(target);
        Assert.Equal(LaserOperationMode.Dashed, target.Mode);
        Assert.Equal(4.5, target.DashLengthMm);
        Assert.Equal(1.5, target.DashGapMm);
    }

    [Theory]
    [InlineData(1_000_000.0)]
    [InlineData(10_000.1)]
    [InlineData(0.0)]
    [InlineData(-5.0)]
    public void LaserDocument_DeserializeFromJson_RejectsOutOfRangeTextFontSize(double fontSizeMm)
    {
        string text = new string('O', 50);
        string json = $$"""{"Layers":[{"Id":"11111111-1111-1111-1111-111111111111","Mode":"Line","Passes":1,"IsVisible":true,"IsOutputEnabled":true}],"Shapes":[{"$type":"text","LayerId":"11111111-1111-1111-1111-111111111111","Text":"{{text}}","FontSizeMm":{{fontSizeMm.ToString(System.Globalization.CultureInfo.InvariantCulture)}},"IsVisible":true}]}""";

        var ex = Assert.Throws<InvalidDataException>(() => LaserDocument.DeserializeFromJson(json));
        Assert.Contains("font size", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LaserDocument_DeserializeFromJson_RejectsOversizedTextLengthIncludingNestedGroup()
    {
        string oversized = new string('A', ToolpathLimits.DefaultMaxTextLength + 1);
        string json = $$"""{"Layers":[{"Id":"11111111-1111-1111-1111-111111111111","Mode":"Line","Passes":1,"IsVisible":true,"IsOutputEnabled":true}],"Shapes":[{"$type":"group","LayerId":"11111111-1111-1111-1111-111111111111","IsVisible":true,"Children":[{"$type":"text","LayerId":"11111111-1111-1111-1111-111111111111","Text":"{{oversized}}","FontSizeMm":20,"IsVisible":true}]}]}""";

        var ex = Assert.Throws<InvalidDataException>(() => LaserDocument.DeserializeFromJson(json));
        Assert.Contains("characters", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void ToolpathLimits_ValidateTextShape_RejectsNonFiniteFontSize(double fontSizeMm)
    {
        var textShape = new TextShape
        {
            Text = "Test",
            FontSizeMm = fontSizeMm
        };

        var ex = Assert.Throws<ToolpathLimitExceededException>(() => ToolpathLimits.Default.ValidateTextShape(textShape));
        Assert.Equal(nameof(ToolpathLimits.MaxFontSizeMm), ex.LimitName);
    }

    [Fact]
    public void JsonStore_ImportMachineProfiles_StripsWebhooks_WhileLoadMachineProfiles_PreservesThem()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BeamScribeTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new JsonStore(tempDir);
            var localProfile = new MachineProfile
            {
                Name = "Home Assistant Laser",
                EnableJobWebhooks = true,
                JobWebhookUrl = "http://192.168.1.50:8123/api/webhook/beam_{event}",
                AbortJobOnStartWebhookFailure = false
            };

            store.SaveMachineProfiles([localProfile]);
            var loaded = Assert.Single(store.LoadMachineProfiles());
            Assert.True(loaded.EnableJobWebhooks);
            Assert.Equal("http://192.168.1.50:8123/api/webhook/beam_{event}", loaded.JobWebhookUrl);
            Assert.False(loaded.AbortJobOnStartWebhookFailure);

            string exportPath = Path.Combine(tempDir, "shared_profiles.json");
            JsonStore.ExportMachineProfiles(exportPath,
            [
                localProfile,
                new MachineProfile
                {
                    Name = "Clean Profile",
                    EnableJobWebhooks = false,
                    JobWebhookUrl = string.Empty,
                    AbortJobOnStartWebhookFailure = true
                }
            ]);

            var imported = JsonStore.ImportMachineProfiles(exportPath, out int strippedCount);
            Assert.Equal(2, imported.Count);
            Assert.Equal(1, strippedCount);

            foreach (var profile in imported)
            {
                Assert.False(profile.EnableJobWebhooks);
                Assert.Equal(string.Empty, profile.JobWebhookUrl);
                Assert.True(profile.AbortJobOnStartWebhookFailure);
            }

            var importedViaDefaultOverload = JsonStore.ImportMachineProfiles(exportPath);
            Assert.All(importedViaDefaultOverload, p =>
            {
                Assert.False(p.EnableJobWebhooks);
                Assert.Equal(string.Empty, p.JobWebhookUrl);
                Assert.True(p.AbortJobOnStartWebhookFailure);
            });
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
