using BeamScribe.Core.Models;

namespace BeamScribe.Core.Import;

public interface ISvgImporter : IVectorImporter
{
    ImportResult ImportXml(string svgXml, string groupName, LaserDocument document, ImportOptions? options = null);
}
