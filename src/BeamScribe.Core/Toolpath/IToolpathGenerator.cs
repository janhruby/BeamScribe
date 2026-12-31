using BeamScribe.Core.Models;

namespace BeamScribe.Core.Toolpath;

public interface IToolpathGenerator
{
    ToolpathJob Generate(LaserDocument document, MachineProfile profile, CancellationToken cancellationToken = default);
}
