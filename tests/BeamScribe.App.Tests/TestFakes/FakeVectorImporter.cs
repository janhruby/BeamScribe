using BeamScribe.App.Services;
using BeamScribe.Core.Import;
using BeamScribe.Core.Models;

namespace BeamScribe.App.Tests.TestFakes;

internal sealed class FakeVectorImporter : IVectorImporterService
{
    private readonly DxfImporter _dxf = new();
    private readonly SvgImporter _svg = new();

    public Func<string, LaserDocument, ImportOptions, ImportResult>? ImportDxfHandler { get; set; }
    public Func<string, LaserDocument, ImportOptions, ImportResult>? ImportSvgHandler { get; set; }

    public ImportResult ImportDxf(string path, LaserDocument targetDocument, ImportOptions options) =>
        ImportDxfHandler is not null ? ImportDxfHandler(path, targetDocument, options) : _dxf.ImportFile(path, targetDocument, options);

    public ImportResult ImportSvg(string path, LaserDocument targetDocument, ImportOptions options) =>
        ImportSvgHandler is not null ? ImportSvgHandler(path, targetDocument, options) : _svg.ImportFile(path, targetDocument, options);
}
