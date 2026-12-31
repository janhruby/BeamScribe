using BeamScribe.App.Services;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Tests.TestFakes;

internal sealed class FakeProjectSerializer : IProjectSerializer
{
    public Func<LaserDocument, string>? SerializeHandler { get; set; }
    public Func<string, LaserDocument>? DeserializeHandler { get; set; }

    public string Serialize(LaserDocument document) =>
        SerializeHandler is not null ? SerializeHandler(document) : document.SerializeToJson();

    public LaserDocument Deserialize(string json) =>
        DeserializeHandler is not null ? DeserializeHandler(json) : LaserDocument.DeserializeFromJson(json);
}
