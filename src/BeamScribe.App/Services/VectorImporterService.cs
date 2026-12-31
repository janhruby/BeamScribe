using BeamScribe.Core.Import;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Services;

public sealed class VectorImporterService(ISvgImporter svgImporter, IDxfImporter dxfImporter) : IVectorImporterService
{
    public ImportResult ImportDxf(string filePath, LaserDocument document, ImportOptions options) =>
        dxfImporter.ImportFile(filePath, document, options);

    public ImportResult ImportSvg(string filePath, LaserDocument document, ImportOptions options) =>
        svgImporter.ImportFile(filePath, document, options);
}
