using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Storage;

public sealed class JsonStore : IJsonStore
{
    public const long MaxJsonFileBytes = 25L * 1024 * 1024;

    public string BaseDirectory { get; }

    public string MachineProfilesPath => Path.Combine(BaseDirectory, "machine_profiles.json");
    public string CuttingPresetsPath => Path.Combine(BaseDirectory, "cutting_presets.json");
    public string AppSettingsPath => Path.Combine(BaseDirectory, "settings.json");

    public List<string> LoadWarnings { get; } = [];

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
            DefaultCatalogFactory.CreateDefaultMachineProfiles,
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
            DefaultCatalogFactory.CreateDefaultCuttingPresets,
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

    public void SaveSettings(AppSettings settings)
    {
        Directory.CreateDirectory(BaseDirectory);
        File.WriteAllText(AppSettingsPath, JsonSerializer.Serialize(settings, BeamScribeJsonContext.Default.AppSettings));
    }

    public void ExportPresetsFile(string filePath, IEnumerable<CuttingPreset> presets) =>
        ExportPresets(filePath, presets);

    public List<CuttingPreset> ImportPresetsFile(string filePath) =>
        ImportPresets(filePath);

    public void ExportMachineProfilesFile(string filePath, IEnumerable<MachineProfile> profiles) =>
        ExportMachineProfiles(filePath, profiles);

    public List<MachineProfile> ImportMachineProfilesFile(string filePath) =>
        ImportMachineProfiles(filePath);

    public static void ExportPresets(string filePath, IEnumerable<CuttingPreset> presets) =>
        File.WriteAllText(filePath, JsonSerializer.Serialize(presets, BeamScribeJsonContext.Default.IEnumerableCuttingPreset));

    public static List<CuttingPreset> ImportPresets(string filePath)
    {
        var raw = JsonSerializer.Deserialize(ReadJsonTextWithLimit(filePath), BeamScribeJsonContext.Default.ListCuttingPreset);
        return MachineProfileLimits.SanitizeList(raw);
    }

    public static void ExportMachineProfiles(string filePath, IEnumerable<MachineProfile> profiles) =>
        File.WriteAllText(filePath, JsonSerializer.Serialize(profiles, BeamScribeJsonContext.Default.IEnumerableMachineProfile));

    public static List<MachineProfile> ImportMachineProfiles(string filePath) =>
        ImportMachineProfiles(filePath, out _);

    public static List<MachineProfile> ImportMachineProfiles(string filePath, out int strippedWebhookProfileCount)
    {
        var raw = JsonSerializer.Deserialize(ReadJsonTextWithLimit(filePath), BeamScribeJsonContext.Default.ListMachineProfile);
        var sanitized = MachineProfileLimits.SanitizeList(raw);
        strippedWebhookProfileCount = 0;
        foreach (var profile in sanitized)
        {
            if (profile.EnableJobWebhooks || !string.IsNullOrEmpty(profile.JobWebhookUrl))
            {
                strippedWebhookProfileCount++;
            }

            profile.EnableJobWebhooks = false;
            profile.JobWebhookUrl = string.Empty;
            profile.AbortJobOnStartWebhookFailure = true;
        }

        return sanitized;
    }

    public static List<MachineProfile> CreateDefaultMachineProfiles() =>
        DefaultCatalogFactory.CreateDefaultMachineProfiles();

    public static List<CuttingPreset> CreateDefaultCuttingPresets() =>
        DefaultCatalogFactory.CreateDefaultCuttingPresets();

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

    private static string ReadJsonTextWithLimit(string filePath)
    {
        var fileInfo = new FileInfo(filePath);
        if (fileInfo.Length > MaxJsonFileBytes)
        {
            throw new InvalidDataException($"JSON file exceeds maximum supported size of {MaxJsonFileBytes / (1024 * 1024)} MB.");
        }
        return File.ReadAllText(filePath);
    }
}
