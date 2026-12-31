using BeamScribe.Core.Import;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Services;

public interface IVectorImporterService
{
    ImportResult ImportDxf(string filePath, LaserDocument document, ImportOptions options);
    ImportResult ImportSvg(string filePath, LaserDocument document, ImportOptions options);
}
