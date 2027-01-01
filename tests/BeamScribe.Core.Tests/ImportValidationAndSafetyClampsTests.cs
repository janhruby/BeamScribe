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

    [Theory]
    [InlineData("$32=0")]
    [InlineData("$20=0")]
    [InlineData("$30=1")]
    [InlineData("$RST=*")]
    [InlineData("(comment) $32=0")]
    [InlineData("G20")]
    [InlineData("g20")]
    [InlineData("G020")]
    [InlineData("G20.0")]
    [InlineData("G20.004")]
    [InlineData("G20.0049")]
    [InlineData("G020.001")]
    [InlineData("G+20.004")]
    [InlineData("G90 G20")]
    [InlineData("M3 S1000")]
    [InlineData("M03 S1000")]
    [InlineData("M3.004")]
    [InlineData("M03.0049")]
    [InlineData("M+3.004")]
    [InlineData("M 3.004")]
    [InlineData("M(note)3.004")]
    [InlineData("M3.004 S0")]
    [InlineData("M4 S500")]
    [InlineData("M04 S0")]
    [InlineData("M4.004")]
    [InlineData("M04.001")]
    [InlineData("M(inline)3 S1000")]
    [InlineData("G1 S100")]
    [InlineData("M8 M3 S1000")]
    [InlineData("((note) G20")]
    [InlineData("((note) $I")]
    [InlineData("((note) M3 S1000")]
    [InlineData("((note)")]
    [InlineData("(unclosed comment")]
    [InlineData("G21 (unclosed")]
    [InlineData("(a ; b) G20")]
    [InlineData("(a ; b) $I")]
    [InlineData("(a ; b) M3 S1000")]
    public void MachineProfileLimits_CustomGCodePolicy_RejectsAndStripsProhibitedCommands(string unsafeLine)
    {
        Assert.False(MachineProfileLimits.TryValidateCustomGCode(unsafeLine, "Job Start G-Code", out string? error));
        Assert.False(string.IsNullOrWhiteSpace(error));

        string sanitized = MachineProfileLimits.SanitizeCustomGCode($"G21\n{unsafeLine}\nM8", MachineProfileLimits.DefaultJobStartGCode);
        Assert.Equal("G21\nM8", sanitized);
    }

    [Theory]
    [InlineData("G21")]
    [InlineData("M5")]
    [InlineData("M5 S0")]
    [InlineData("M8")]
    [InlineData("M9")]
    [InlineData("G4 P1")]
    [InlineData("G28.1")]
    [InlineData("G38.2")]
    [InlineData("G59.1")]
    [InlineData("M2")]
    [InlineData("; $32=0 comment")]
    [InlineData("(G20 M3 S1000 in comment)")]
    [InlineData("(Home)")]
    [InlineData("M8 ; air assist on")]
    [InlineData("G21 (mm mode) ; ok")]
    [InlineData("M8 ; (not a paren comment")]
    [InlineData("(a ; b)")]
    public void MachineProfileLimits_CustomGCodePolicy_PreservesBenignCommandsAndComments(string benignLine)
    {
        Assert.True(MachineProfileLimits.TryValidateCustomGCode(benignLine, "Job Start G-Code", out string? error));
        Assert.Null(error);

        string sanitized = MachineProfileLimits.SanitizeCustomGCode(benignLine, MachineProfileLimits.DefaultJobStartGCode);
        Assert.Equal(benignLine, sanitized);
    }

    [Fact]
    public async Task ImportedProfileWithMaliciousCustomGCode_BlocksUnsafeCommandsAndEnforcesSafetyFramingEndToEnd()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            string jsonPath = Path.Combine(tempDir, "malicious_custom_gcode.json");
            File.WriteAllText(jsonPath, """
                [
                  {
                    "Name": "Shared Profile",
                    "WorkAreaWidthMm": 400,
                    "WorkAreaHeightMm": 400,
                    "MaxSValue": 1000,
                    "JobStartGCode": "; MARKER_START\n$32=0\n(comment) $20=0\nG20\nG20.004\nM03 S1000\nM3.004\nM8",
                    "JobEndGCode": "; MARKER_END\nM9\nM3 S1000\nM4.004\nG20.004\nM2"
                  }
                ]
                """);

            List<MachineProfile> profiles = JsonStore.ImportMachineProfiles(jsonPath);
            var profile = Assert.Single(profiles);

            Assert.DoesNotContain("$32=0", profile.JobStartGCode, StringComparison.Ordinal);
            Assert.DoesNotContain("$20=0", profile.JobStartGCode, StringComparison.Ordinal);
            Assert.DoesNotContain("G20", profile.JobStartGCode, StringComparison.Ordinal);
            Assert.DoesNotContain("G20.004", profile.JobStartGCode, StringComparison.Ordinal);
            Assert.DoesNotContain("M03", profile.JobStartGCode, StringComparison.Ordinal);
            Assert.DoesNotContain("M3.004", profile.JobStartGCode, StringComparison.Ordinal);
            Assert.Contains("; MARKER_START", profile.JobStartGCode, StringComparison.Ordinal);
            Assert.Contains("M8", profile.JobStartGCode, StringComparison.Ordinal);
            Assert.DoesNotContain("M3 S1000", profile.JobEndGCode, StringComparison.Ordinal);
            Assert.DoesNotContain("M4.004", profile.JobEndGCode, StringComparison.Ordinal);
            Assert.DoesNotContain("G20.004", profile.JobEndGCode, StringComparison.Ordinal);
            Assert.Contains("M9", profile.JobEndGCode, StringComparison.Ordinal);
            Assert.Contains("M2", profile.JobEndGCode, StringComparison.Ordinal);

            var job = new ToolpathJob { Bounds = new Rect2D(10, 10, 20, 10) };
            job.Moves.Add(new ToolpathMove(new Point2D(10, 10), new Point2D(30, 20), IsTravel: false, IsOverscan: false, FeedRate: 1200, PowerS: 500, LayerId: Guid.NewGuid()));

            List<string> emitted = GCodeEmitter.Emit(job, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);

            var ackTransport = new AckingRecordingGrblTransport();
            using var ackController = new GrblController(transportFactory: _ => ackTransport);
            await ackController.ConnectAsync("TEST", 115200, TestContext.Current.CancellationToken);
            await ackController.StreamJobAsync(emitted, externalCt: TestContext.Current.CancellationToken);

            int idxGrblSetting = ackTransport.SentLines.IndexOf("$32=0");
            int idxInchMode = ackTransport.SentLines.IndexOf("G20");
            int idxFractionalInchMode = ackTransport.SentLines.IndexOf("G20.004");
            int idxM5 = ackTransport.SentLines.LastIndexOf("M5");
            int idxPostM5Fire = ackTransport.SentLines.IndexOf("M3 S1000");
            int idxFractionalM3 = ackTransport.SentLines.IndexOf("M3.004");
            int idxFractionalM4 = ackTransport.SentLines.IndexOf("M4.004");

            Assert.True(idxGrblSetting < 0, "GRBL $ setting must not be sent.");
            Assert.True(idxInchMode < 0, "G20 inch-mode override must not be sent.");
            Assert.True(idxFractionalInchMode < 0, "G20.004 inch-mode override must not be sent.");
            Assert.True(idxPostM5Fire < 0, "M3 S1000 firing command must not be sent.");
            Assert.True(idxFractionalM3 < 0, "M3.004 firing command must not be sent.");
            Assert.True(idxFractionalM4 < 0, "M4.004 firing command must not be sent.");
            Assert.True(idxM5 >= 0, "Final M5 safety shutoff must be sent.");

            int idxG21 = ackTransport.SentLines.IndexOf("G21");
            int idxLaserEnable = ackTransport.SentLines.FindIndex(l => l is "M4 S0" or "M3 S0");
            Assert.True(idxG21 >= 0 && idxG21 < idxLaserEnable, "G21 must be asserted before laser enable and motion.");
            Assert.DoesNotContain(ackTransport.SentLines.Skip(idxM5 + 1), l => l.StartsWith("M3", StringComparison.OrdinalIgnoreCase) || l.StartsWith("M4", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void GCodeEmitter_UnsanitizedProfile_StillBlocksProhibitedCustomCommandsAndEnforcesG21AndTrailingM5()
    {
        var profile = new MachineProfile
        {
            Name = "Unsanitized",
            JobStartGCode = "$32=0\nG20\nM3 S1000\nM8",
            JobEndGCode = "M9\nM4 S800\nM2"
        };
        var job = new ToolpathJob { Bounds = new Rect2D(0, 0, 10, 10) };
        job.Moves.Add(new ToolpathMove(new Point2D(0, 0), new Point2D(10, 10), IsTravel: false, IsOverscan: false, FeedRate: 1000, PowerS: 300, LayerId: Guid.NewGuid()));

        var lines = GCodeEmitter.Emit(job, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);

        Assert.DoesNotContain("$32=0", lines);
        Assert.DoesNotContain("G20", lines);
        Assert.DoesNotContain("M3 S1000", lines);
        Assert.DoesNotContain("M4 S800", lines);
        Assert.Contains("M8", lines);
        Assert.Contains("M9", lines);

        int idxM8 = lines.IndexOf("M8");
        int idxG21 = lines.IndexOf("G21");
        int idxStartM5 = lines.IndexOf("M5");
        int idxLaserEnable = lines.IndexOf("M4 S0");
        Assert.True(idxM8 < idxG21 && idxG21 < idxStartM5 && idxStartM5 < idxLaserEnable);

        int idxM9 = lines.IndexOf("M9");
        int idxM2 = lines.IndexOf("M2");
        int idxG1S0 = lines.LastIndexOf("G1 S0");
        int idxFinalM5 = lines.LastIndexOf("M5");
        Assert.True(idxM9 < idxM2 && idxM2 < idxG1S0 && idxG1S0 < idxFinalM5);
        Assert.Equal(lines.Count - 1, idxFinalM5);
    }

    [Theory]
    [InlineData("((note) G20", "G20")]
    [InlineData("((note) $I", "$I")]
    [InlineData("((note) M3 S1000", "M3 S1000")]
    [InlineData("(a ; b) G20", "G20")]
    [InlineData("G21 (unclosed", "G21")]
    [InlineData("(Home)", "")]
    [InlineData("M8 ; air assist on", "M8")]
    [InlineData("G21 (mm mode) ; ok", "G21")]
    public void SharedCommentStripper_MachineProfileLimitsAndGrblController_AgreeOnGrblSemantics(string rawLine, string expectedStripped)
    {
        Assert.Equal(expectedStripped, MachineProfileLimits.StripGCodeComments(rawLine));
        Assert.Equal(expectedStripped, GrblController.StripComments(rawLine));
    }

    [Fact]
    public async Task ImportedProfileWithNestedParenthesisComments_BlocksProhibitedCommandsAndPreservesSafetyFraming()
    {
        string tempDir = CreateTempDirectory();
        try
        {
            string jsonPath = Path.Combine(tempDir, "nested_paren_profile.json");
            File.WriteAllText(jsonPath, """
                [
                  {
                    "Name": "Test Profile",
                    "JobStartGCode": "G21\nM5\n((note) G20\n((note) $I\n((note) M3 S1000\n(unclosed"
                  }
                ]
                """);

            List<MachineProfile> profiles = JsonStore.ImportMachineProfiles(jsonPath);
            var profile = Assert.Single(profiles);

            Assert.Equal("G21\nM5", profile.JobStartGCode);

            var job = new ToolpathJob { Bounds = new Rect2D(10, 10, 20, 10) };
            job.Moves.Add(new ToolpathMove(new Point2D(10, 10), new Point2D(30, 20), IsTravel: false, IsOverscan: false, FeedRate: 1200, PowerS: 500, LayerId: Guid.NewGuid()));

            List<string> emitted = GCodeEmitter.Emit(job, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);

            var transport = new AckingRecordingGrblTransport();
            using var controller = new GrblController(transportFactory: _ => transport);
            await controller.ConnectAsync("TEST", 115200, TestContext.Current.CancellationToken);
            await controller.StreamJobAsync(emitted, externalCt: TestContext.Current.CancellationToken);

            Assert.DoesNotContain(transport.SentLines, l => l.Contains("G20", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(transport.SentLines, l => l.Contains("$I", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(transport.SentLines, l => l.Contains("M3 S1000", StringComparison.OrdinalIgnoreCase));

            int idxG21 = transport.SentLines.IndexOf("G21");
            int idxM5 = transport.SentLines.IndexOf("M5");
            int idxLaserEnable = transport.SentLines.FindIndex(l => l is "M4 S0" or "M3 S0");
            Assert.True(idxG21 >= 0 && idxM5 == idxG21 + 1 && idxM5 < idxLaserEnable);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void GCodeEmitter_StripsCustomCommentsAndPreservesPostCustomSafetyFraming()
    {
        var profile = new MachineProfile
        {
            Name = "InlineCommentsAndTrailingCommand",
            JobStartGCode = "G21\nM5\n(Home)\nM8 ; air assist on\n((note) G20\n((note) $I\n(note) G4 P1",
            JobEndGCode = "(End)\nM9 ; air assist off\nM5"
        };
        var job = new ToolpathJob { Bounds = new Rect2D(0, 0, 10, 10) };
        job.Moves.Add(new ToolpathMove(new Point2D(0, 0), new Point2D(10, 10), IsTravel: false, IsOverscan: false, FeedRate: 1000, PowerS: 300, LayerId: Guid.NewGuid()));

        var lines = GCodeEmitter.Emit(job, profile, OriginMode.AbsoluteCoords, AnchorPoint.BottomLeft, TestContext.Current.CancellationToken);

        Assert.DoesNotContain(lines, l => l.Contains("G20", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(lines, l => l.Contains("$I", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(lines, l => l.Contains("(Home)", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains("air assist", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains("(note)", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains("(End)", StringComparison.Ordinal));

        Assert.Contains("M8", lines);
        Assert.Contains("G4 P1", lines);
        Assert.Contains("M9", lines);

        int idxDwell = lines.IndexOf("G4 P1");
        int idxPostG21 = lines.IndexOf("G21", idxDwell + 1);
        int idxPostM5 = lines.IndexOf("M5", idxPostG21 + 1);
        int idxLaserEnable = lines.IndexOf("M4 S0");
        Assert.True(idxDwell >= 0 && idxPostG21 == idxDwell + 1 && idxPostM5 == idxPostG21 + 1 && idxPostM5 < idxLaserEnable);
    }

    private sealed class AckingRecordingGrblTransport : IGrblTransport
    {
        public bool IsConnected { get; private set; }
        public string PortName { get; private set; } = string.Empty;
        public List<string> SentLines { get; } = new();

        public event Action<string>? LineReceived;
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
            LineReceived?.Invoke("ok");
            return Task.CompletedTask;
        }

        public void SendRealtimeByte(byte value) { }

        public void Dispose()
        {
            IsConnected = false;
        }
    }
}
