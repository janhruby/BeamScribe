using BeamScribe.Core.Models;

namespace BeamScribe.Core.Import;

public interface IVectorImporter
{
    ImportResult ImportFile(string filePath, LaserDocument document, ImportOptions? options = null);
}
