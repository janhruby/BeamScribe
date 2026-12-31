using BeamScribe.Core.Models;

namespace BeamScribe.App.Services;

public interface IProjectSerializer
{
    string Serialize(LaserDocument document);
    LaserDocument Deserialize(string json);
}
