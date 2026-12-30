using BeamScribe.Core.Models;

namespace BeamScribe.App.Services;

public sealed class JsonProjectSerializer : IProjectSerializer
{
    public string Serialize(LaserDocument document) => document.SerializeToJson();
    public LaserDocument Deserialize(string json) => LaserDocument.DeserializeFromJson(json);
}
