using BeamScribe.Core.Models;

namespace BeamScribe.Core.Storage;

public static class DefaultCatalogFactory
{
    public static List<MachineProfile> CreateDefaultMachineProfiles() =>
    [
        new MachineProfile
        {
            Name = "Vevor 400x400 GRBL",
            WorkAreaWidthMm = 400,
            WorkAreaHeightMm = 400,
            BaudRate = 115200,
            MaxSValue = 1000,
            LaserCommandMode = LaserCommandMode.M4Dynamic,
            HasHoming = true,
            HomeBeforeStart = true,
            DefaultOriginMode = OriginMode.AbsoluteCoords,
            FramePowerPercent = 1.5,
            FrameSpeedMmPerMin = 3000,
            FirePowerPercent = 1.5,
            CurveToleranceMm = 0.05,
            AutoConnectOnStartup = true,
            StreamingMode = GrblStreamingMode.Synchronous,
            RxBufferSizeBytes = 64,
            StatusPollIntervalMs = 250,
            PollStatusDuringJob = true,
            DtrEnable = true,
            RtsEnable = true,
            UseCrLfLineEndings = false,
            CommandAckTimeoutSeconds = 60,
            UseCompactGCode = true,
            JobStartGCode = MachineProfileLimits.DefaultJobStartGCode,
            JobEndGCode = MachineProfileLimits.DefaultJobEndGCode
        }
    ];

    public static List<CuttingPreset> CreateDefaultCuttingPresets() =>
    [
        new CuttingPreset
        {
            Name = "3mm Basswood / Plywood - Cut",
            Material = "Plywood",
            ThicknessMm = 3.0,
            Mode = LaserOperationMode.Line,
            SpeedMmPerMin = 350,
            PowerPercent = 95,
            Passes = 2,
            KerfOffsetMm = 0.08,
            Notes = "Air assist recommended"
        },
        new CuttingPreset
        {
            Name = "3mm Plywood - Line Score",
            Material = "Plywood",
            ThicknessMm = 3.0,
            Mode = LaserOperationMode.Line,
            SpeedMmPerMin = 1500,
            PowerPercent = 35,
            Passes = 1
        },
        new CuttingPreset
        {
            Name = "3mm Plywood - Fill Engrave",
            Material = "Plywood",
            ThicknessMm = 3.0,
            Mode = LaserOperationMode.Fill,
            SpeedMmPerMin = 2400,
            PowerPercent = 50,
            Passes = 1,
            HatchIntervalMm = 0.12,
            HatchAngleDeg = 0,
            OverscanMm = 2.5
        },
        new CuttingPreset
        {
            Name = "Cardboard 2mm - Cut",
            Material = "Cardboard",
            ThicknessMm = 2.0,
            Mode = LaserOperationMode.Line,
            SpeedMmPerMin = 900,
            PowerPercent = 75,
            Passes = 1
        },
        new CuttingPreset
        {
            Name = "Leather - Fill Engrave",
            Material = "Leather",
            ThicknessMm = 2.0,
            Mode = LaserOperationMode.Fill,
            SpeedMmPerMin = 2500,
            PowerPercent = 35,
            Passes = 1,
            HatchIntervalMm = 0.10,
            OverscanMm = 2.5
        },
        new CuttingPreset
        {
            Name = "Black Acrylic 3mm - Cut",
            Material = "Acrylic",
            ThicknessMm = 3.0,
            Mode = LaserOperationMode.Line,
            SpeedMmPerMin = 220,
            PowerPercent = 100,
            Passes = 3,
            KerfOffsetMm = 0.10
        }
    ];
}
