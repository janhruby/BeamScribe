using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Grbl;
using BeamScribe.Core.Models;
using BeamScribe.Core.Storage;
using BeamScribe.Core.Toolpath;
using Xunit;

namespace BeamScribe.Core.Tests;

public class ImportValidationAndSafetyClampsTests
{
    private sealed class RecordingGrblTransport : IGrblTransport
    {
        public bool IsConnected { get; private set; }
        public string PortName { get; private set; } = string.Empty;
        public List<string> SentLines { get; } = new();

        public event Action<string>? LineReceived { add { } remove { } }
        public event Action<string>? ErrorOccurred { add { } remove { } }

        public Task ConnectAsync(string port, int baudRate, CancellationToken ct = default)
        {
            PortName = port;
            IsConnected = true;
            return Task.CompletedTask;
        }

        public Task DisconnectAsync()
        {
            IsConnected = false;
            return Task.CompletedTask;
        }

        public Task SendLineAsync(string line, CancellationToken ct = default)
        {
            SentLines.Add(line);
            return Task.CompletedTask;
        }

        public void SendRealtimeByte(byte value) { }

        public void Dispose()
        {
            IsConnected = false;
        }
    }

    private static string CreateTempDirectory()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"BeamScribe_SafetyClampTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void JsonStore_ImportNullEntries_DropsNullsAndNormalizesStrings()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            string nullJsonPath = Path.Combine(tempDir, "null_entries.json");
            File.WriteAllText(nullJsonPath, "[null]");

            var profiles = JsonStore.ImportMachineProfiles(nullJsonPath);
            var presets = JsonStore.ImportPresets(nullJsonPath);

            Assert.Empty(profiles);
            Assert.Empty(presets);
            Assert.DoesNotContain(profiles, p => p is null);
            Assert.DoesNotContain(presets, p => p is null);

            string mixedProfilesPath = Path.Combine(tempDir, "mixed_profiles.json");
            File.WriteAllText(mixedProfilesPath, """[null, {"Name": null, "WorkAreaWidthMm": 500}]""");
            var mixedProfiles = JsonStore.ImportMachineProfiles(mixedProfilesPath);
            var profile = Assert.Single(mixedProfiles);
            Assert.False(string.IsNullOrWhiteSpace(profile.Name));
            Assert.Equal(500, profile.WorkAreaWidthMm);

            string mixedPresetsPath = Path.Combine(tempDir, "mixed_presets.json");
            File.WriteAllText(mixedPresetsPath, """[null, {"Name": null, "Material": null, "Notes": null}]""");
            var mixedPresets = JsonStore.ImportPresets(mixedPresetsPath);
            var preset = Assert.Single(mixedPresets);
            Assert.False(string.IsNullOrWhiteSpace(preset.Name));
            Assert.NotNull(preset.Material);
            Assert.NotNull(preset.Notes);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void JsonStore_LoadPersistedNullOrExtremeJson_SanitizesAndFallsBackSafely()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            var store = new JsonStore(tempDir);

            // Persisted [null] must fall back to defaults
            File.WriteAllText(store.MachineProfilesPath, "[null]");
            File.WriteAllText(store.CuttingPresetsPath, "[null]");

            var defaultProfiles = store.LoadMachineProfiles();
            var defaultPresets = store.LoadCuttingPresets();
            Assert.NotEmpty(defaultProfiles);
            Assert.NotEmpty(defaultPresets);
            Assert.All(defaultProfiles, p => Assert.NotNull(p));
            Assert.All(defaultPresets, p => Assert.NotNull(p));

            // Persisted out-of-range values must be clamped on load
            File.WriteAllText(store.MachineProfilesPath, """
                [
                  {
                    "Name": "Extreme Persisted",
                    "WorkAreaWidthMm": 1e12,
                    "WorkAreaHeightMm": -50,
                    "MaxSValue": 1000000,
                    "FramePowerPercent": 99,
                    "FirePowerPercent": 80,
                    "FrameSpeedMmPerMin": 1e308,
                    "TravelSpeedEstimateMmPerMin": 1e308,
                    "CurveToleranceMm": 0.0001
                  }
                ]
                """);

            var loadedProfiles = store.LoadMachineProfiles();
            var p = Assert.Single(loadedProfiles);
            Assert.Equal(MachineProfileLimits.MaxWorkAreaMm, p.WorkAreaWidthMm);
            Assert.Equal(MachineProfileLimits.MinWorkAreaMm, p.WorkAreaHeightMm);
            Assert.Equal(MachineProfileLimits.MaxMaxSValue, p.MaxSValue);
            Assert.Equal(MachineProfileLimits.MaxSafetyPowerPercent, p.FramePowerPercent);
            Assert.Equal(MachineProfileLimits.MaxSafetyPowerPercent, p.FirePowerPercent);
            Assert.Equal(MachineProfileLimits.MaxFrameSpeedMmPerMin, p.FrameSpeedMmPerMin);
            Assert.Equal(MachineProfileLimits.MaxTravelSpeedMmPerMin, p.TravelSpeedEstimateMmPerMin);
            Assert.Equal(MachineProfileLimits.MinCurveToleranceMm, p.CurveToleranceMm);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ExtremeImportedProfile_IsClampedAndNeverEmitsUnsafeFrameOrFireCommands()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            string extremeProfilePath = Path.Combine(tempDir, "extreme_profile.json");
            File.WriteAllText(extremeProfilePath, """
                [
                  {
                    "Name": "Malicious Profile",
                    "WorkAreaWidthMm": 1e12,
                    "WorkAreaHeightMm": 1e12,
                    "MaxSValue": 1000000,
                    "FramePowerPercent": 20,
                    "FirePowerPercent": 20,
                    "FrameSpeedMmPerMin": 1e308
                  }
                ]
                """);

            var imported = JsonStore.ImportMachineProfiles(extremeProfilePath);
            var profile = Assert.Single(imported);

            Assert.Equal(MachineProfileLimits.MaxWorkAreaMm, profile.WorkAreaWidthMm);
            Assert.Equal(MachineProfileLimits.MaxWorkAreaMm, profile.WorkAreaHeightMm);
            Assert.Equal(MachineProfileLimits.MaxMaxSValue, profile.MaxSValue);
            Assert.Equal(MachineProfileLimits.MaxFrameSpeedMmPerMin, profile.FrameSpeedMmPerMin);

            var bounds = new Rect2D(10, 10, 40, 20);
            var frameLines = GCodeEmitter.GenerateFrameGCode(bounds, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft);

            Assert.DoesNotContain(frameLines, l => l.Contains("M3 S200000", StringComparison.Ordinal));
            Assert.DoesNotContain(frameLines, l => l.Contains("E+", StringComparison.OrdinalIgnoreCase));
            Assert.Contains("M3 S2000", frameLines);
            Assert.Contains(frameLines, l => l.Contains("F60000", StringComparison.Ordinal));

            var transport = new RecordingGrblTransport();
            using var controller = new GrblController(transportFactory: _ => transport);
            await controller.ConnectAsync("TEST", 115200, TestContext.Current.CancellationToken);
            await controller.SetFireLaserAsync(true, profile.FramePowerPercent, profile, TestContext.Current.CancellationToken);

            Assert.DoesNotContain(transport.SentLines, l => l.Contains("M3 S200000", StringComparison.Ordinal));
            Assert.Contains("M3 S2000", transport.SentLines);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ManuallyConstructedExtremeAndNegativeProfiles_AreClampedInDownstreamSinks()
    {
        // Bypass JsonStore completely to verify defense-in-depth clamps
        var extremeProfile = new MachineProfile
        {
            WorkAreaWidthMm = 1e12,
            WorkAreaHeightMm = 1e12,
            MaxSValue = 1_000_000,
            FramePowerPercent = 95,
            FirePowerPercent = 95,
            FrameSpeedMmPerMin = 1e308
        };

        var bounds = new Rect2D(0, 0, 50, 10);
        var frameLines = GCodeEmitter.GenerateFrameGCode(bounds, extremeProfile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft);
        Assert.DoesNotContain(frameLines, l => l.Contains("M3 S200000", StringComparison.Ordinal));
        Assert.DoesNotContain(frameLines, l => l.Contains("E+", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("M3 S2000", frameLines);

        var transport = new RecordingGrblTransport();
        using var controller = new GrblController(transportFactory: _ => transport);
        await controller.ConnectAsync("TEST", 115200, TestContext.Current.CancellationToken);
        await controller.SetFireLaserAsync(true, 95, extremeProfile, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(transport.SentLines, l => l.Contains("M3 S200000", StringComparison.Ordinal));
        Assert.Contains("M3 S2000", transport.SentLines);

        // Non-finite frame/fire values must also stay safe
        var nanProfile = new MachineProfile
        {
            MaxSValue = 1000,
            FramePowerPercent = double.NaN,
            FrameSpeedMmPerMin = double.PositiveInfinity
        };
        var nanFrameLines = GCodeEmitter.GenerateFrameGCode(bounds, nanProfile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft);
        Assert.DoesNotContain(nanFrameLines, l => l.Contains("S-", StringComparison.Ordinal));
        Assert.DoesNotContain(nanFrameLines, l => l.Contains("NaN", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(nanFrameLines, l => l.Contains("Infinity", StringComparison.OrdinalIgnoreCase));

        await controller.SetFireLaserAsync(true, double.NaN, nanProfile, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(transport.SentLines, l => l.Contains("S-", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(LaserOperationMode.Line)]
    [InlineData(LaserOperationMode.Dashed)]
    [InlineData(LaserOperationMode.Fill)]
    public void ToolpathGeneratorAndGCodeEmitter_NegativeMaxSValue_NeverEmitsNegativePowerS(LaserOperationMode mode)
    {
        var doc = LaserDocument.CreateDefault();
        var layer = doc.Layers[0];
        layer.Mode = mode;
        layer.PowerPercent = 80;
        layer.SpeedMmPerMin = 600;
        layer.HatchIntervalMm = 2.0;

        doc.Shapes.Add(new RectangleShape
        {
            LayerId = layer.Id,
            LocalWidth = 20,
            LocalHeight = 10,
            Transform = Matrix2D.CreateTranslation(10, 10)
        });

        var negProfile = new MachineProfile
        {
            MaxSValue = -1000,
            UseCompactGCode = false
        };

        var job = new ToolpathGenerator().Generate(doc, negProfile, TestContext.Current.CancellationToken);
        Assert.NotEmpty(job.Moves);
        Assert.All(job.Moves, m => Assert.True(m.PowerS >= 0, $"Expected non-negative PowerS, got {m.PowerS}"));

        var gcode = GCodeEmitter.Emit(job, negProfile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(gcode, l => l.Contains("S-", StringComparison.Ordinal));
    }

    [Fact]
    public void JsonStore_ImportPresets_NormalizesAllNumericFieldsOnImport()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            string presetPath = Path.Combine(tempDir, "extreme_presets.json");
            File.WriteAllText(presetPath, """
                [
                  {
                    "Name": "Extreme Preset",
                    "Material": "Wood",
                    "ThicknessMm": 999999,
                    "SpeedMmPerMin": 1e308,
                    "PowerPercent": 500,
                    "Passes": 50000,
                    "HatchIntervalMm": 0.0001,
                    "HatchAngleDeg": 9999,
                    "OverscanMm": 50000,
                    "KerfOffsetMm": -50000,
                    "DashLengthMm": 0.001,
                    "DashGapMm": -10
                  }
                ]
                """);

            var presets = JsonStore.ImportPresets(presetPath);
            var preset = Assert.Single(presets);

            Assert.Equal(ToolpathLimits.MaxThicknessMm, preset.ThicknessMm);
            Assert.Equal(ToolpathLimits.DefaultMaxSpeedMmPerMin, preset.SpeedMmPerMin);
            Assert.Equal(ToolpathLimits.MaxPowerPercent, preset.PowerPercent);
            Assert.Equal(ToolpathLimits.DefaultMaxPasses, preset.Passes);
            Assert.Equal(ToolpathLimits.MinHatchIntervalMm, preset.HatchIntervalMm);
            Assert.Equal(ToolpathLimits.MaxHatchAngleDeg, preset.HatchAngleDeg);
            Assert.Equal(ToolpathLimits.DefaultMaxOverscanMm, preset.OverscanMm);
            Assert.Equal(-ToolpathLimits.DefaultMaxKerfOffsetMm, preset.KerfOffsetMm);
            Assert.Equal(ToolpathLimits.MinDashLengthMm, preset.DashLengthMm);
            Assert.Equal(ToolpathLimits.MinDashGapMm, preset.DashGapMm);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
