using System.Text.Json.Serialization;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Storage;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(LaserDocument))]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(IEnumerable<MachineProfile>))]
[JsonSerializable(typeof(List<MachineProfile>))]
[JsonSerializable(typeof(IEnumerable<CuttingPreset>))]
[JsonSerializable(typeof(List<CuttingPreset>))]
internal sealed partial class BeamScribeJsonContext : JsonSerializerContext
{
}
