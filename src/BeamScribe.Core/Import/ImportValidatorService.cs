using BeamScribe.Core.Models;

namespace BeamScribe.Core.Import;

public sealed class ImportValidatorService : IImportValidator
{
    public void Validate(
        ImportResult result,
        LaserDocument document,
        ImportOptions options,
        string fileFormat,
        string detectedUnits,
        int degenerateEntityCount = 0) =>
        ImportValidator.Validate(result, document, options, fileFormat, detectedUnits, degenerateEntityCount);
}
