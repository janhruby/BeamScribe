using BeamScribe.Core.Models;

namespace BeamScribe.Core.Storage;

public interface IJsonStore
{
    string BaseDirectory { get; }
    List<string> LoadWarnings { get; }

    List<MachineProfile> LoadMachineProfiles();
    void SaveMachineProfiles(IEnumerable<MachineProfile> profiles);

    List<CuttingPreset> LoadCuttingPresets();
    void SaveCuttingPresets(IEnumerable<CuttingPreset> presets);

    AppSettings LoadSettings();
    void SaveSettings(AppSettings settings);

    void ExportPresetsFile(string filePath, IEnumerable<CuttingPreset> presets);
    List<CuttingPreset> ImportPresetsFile(string filePath);

    void ExportMachineProfilesFile(string filePath, IEnumerable<MachineProfile> profiles);
    List<MachineProfile> ImportMachineProfilesFile(string filePath);
}
