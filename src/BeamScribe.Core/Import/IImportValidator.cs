using BeamScribe.Core.Models;

namespace BeamScribe.Core.Import;

public interface IImportValidator
{
    void Validate(
        ImportResult result,
        LaserDocument document,
        ImportOptions options,
        string fileFormat,
        string detectedUnits,
        int degenerateEntityCount = 0);
}
