using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Storage;

public sealed class JsonStore
{
    public const long MaxJsonFileBytes = 25L * 1024 * 1024;

    public string BaseDirectory { get; }

    public string MachineProfilesPath => Path.Combine(BaseDirectory, "machine_profiles.json");
    public string CuttingPresetsPath => Path.Combine(BaseDirectory, "cutting_presets.json");
    public string AppSettingsPath => Path.Combine(BaseDirectory, "settings.json");

    public List<string> LoadWarnings { get; } = new();

    public JsonStore(string? baseDirectory = null)
    {
        BaseDirectory = baseDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "BeamScribe");
        Directory.CreateDirectory(BaseDirectory);
    }

    public List<MachineProfile> LoadMachineProfiles() =>
        LoadOrDefault<List<MachineProfile>, List<MachineProfile>>(
            MachineProfilesPath,
            BeamScribeJsonContext.Default.ListMachineProfile,
            CreateDefaultMachineProfiles,
            SaveMachineProfiles,
            MachineProfileLimits.SanitizeList,
            list => list.Count > 0);

    public void SaveMachineProfiles(IEnumerable<MachineProfile> profiles)
    {
        Directory.CreateDirectory(BaseDirectory);
        File.WriteAllText(MachineProfilesPath, JsonSerializer.Serialize(profiles, BeamScribeJsonContext.Default.IEnumerableMachineProfile));
    }

    public List<CuttingPreset> LoadCuttingPresets() =>
        LoadOrDefault<List<CuttingPreset>, List<CuttingPreset>>(
            CuttingPresetsPath,
            BeamScribeJsonContext.Default.ListCuttingPreset,
            CreateDefaultCuttingPresets,
            SaveCuttingPresets,
            MachineProfileLimits.SanitizeList,
            list => list.Count > 0);

    public void SaveCuttingPresets(IEnumerable<CuttingPreset> presets)
    {
        Directory.CreateDirectory(BaseDirectory);
        File.WriteAllText(CuttingPresetsPath, JsonSerializer.Serialize(presets, BeamScribeJsonContext.Default.IEnumerableCuttingPreset));
    }

    public AppSettings LoadSettings() =>
        LoadOrDefault<AppSettings, AppSettings>(
            AppSettingsPath,
            BeamScribeJsonContext.Default.AppSettings,
            () => new AppSettings(),
            SaveSettings,
            settings => settings ?? new AppSettings(),
            settings => settings != null);

    private TResult LoadOrDefault<TRaw, TResult>(
        string path,
        JsonTypeInfo<TRaw> jsonTypeInfo,
        Func<TResult> defaultFactory,
        Action<TResult> saveAction,
        Func<TRaw?, TResult> sanitize,
        Func<TResult, bool> isValid)
    {
        if (File.Exists(path))
        {
            try
            {
                var raw = JsonSerializer.Deserialize(ReadJsonTextWithLimit(path), jsonTypeInfo);
                var sanitized = sanitize(raw);
                if (isValid(sanitized)) return sanitized;
            }
            catch (Exception ex)
            {
                BackupCorruptFile(path, ex.Message);
            }
        }

        var defaults = defaultFactory();
        saveAction(defaults);
        return defaults;
    }

    private void BackupCorruptFile(string path, string reason)
    {
        try
        {
            string stamp = DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            string backupPath = $"{path}.corrupt.{stamp}.bak";
            File.Move(path, backupPath, overwrite: true);
            LoadWarnings.Add($"Corrupt config '{Path.GetFileName(path)}' backed up to '{Path.GetFileName(backupPath)}': {reason}");
        }
        catch (Exception backupEx)
        {
            LoadWarnings.Add($"Corrupt config '{Path.GetFileName(path)}' could not be backed up: {backupEx.Message}");
        }
    }

    public void SaveSettings(AppSettings settings)
    {
        Directory.CreateDirectory(BaseDirectory);
        File.WriteAllText(AppSettingsPath, JsonSerializer.Serialize(settings, BeamScribeJsonContext.Default.AppSettings));
    }

    public static void ExportPresets(string filePath, IEnumerable<CuttingPreset> presets)
    {
        File.WriteAllText(filePath, JsonSerializer.Serialize(presets, BeamScribeJsonContext.Default.IEnumerableCuttingPreset));
    }

    public static List<CuttingPreset> ImportPresets(string filePath)
    {
        var raw = JsonSerializer.Deserialize(ReadJsonTextWithLimit(filePath), BeamScribeJsonContext.Default.ListCuttingPreset);
        return MachineProfileLimits.SanitizeList(raw);
    }

    public static void ExportMachineProfiles(string filePath, IEnumerable<MachineProfile> profiles)
    {
        File.WriteAllText(filePath, JsonSerializer.Serialize(profiles, BeamScribeJsonContext.Default.IEnumerableMachineProfile));
    }

    public static List<MachineProfile> ImportMachineProfiles(string filePath)
    {
        var raw = JsonSerializer.Deserialize(ReadJsonTextWithLimit(filePath), BeamScribeJsonContext.Default.ListMachineProfile);
        return MachineProfileLimits.SanitizeList(raw);
    }

    private static string ReadJsonTextWithLimit(string filePath)
    {
        var fileInfo = new FileInfo(filePath);
        if (fileInfo.Length > MaxJsonFileBytes)
        {
            throw new InvalidDataException($"JSON file exceeds maximum supported size of {MaxJsonFileBytes / (1024 * 1024)} MB.");
        }
        return File.ReadAllText(filePath);
    }

    public static List<MachineProfile> CreateDefaultMachineProfiles() => new()
    {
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
            ReturnToOriginOnFinish = true,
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
    };

    public static List<CuttingPreset> CreateDefaultCuttingPresets() => new()
    {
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
    };
}
