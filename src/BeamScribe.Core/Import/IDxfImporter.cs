using BeamScribe.Core.Models;
using IxMilia.Dxf;

namespace BeamScribe.Core.Import;

public interface IDxfImporter : IVectorImporter
{
    ImportResult ImportDxf(DxfFile dxf, string groupName, LaserDocument document, ImportOptions? options = null);
}
