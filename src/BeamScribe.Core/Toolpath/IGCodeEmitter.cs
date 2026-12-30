using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Toolpath;

public interface IGCodeEmitter
{
    List<string> Emit(
        ToolpathJob job,
        MachineProfile profile,
        OriginMode originMode,
        AnchorPoint jobAnchor,
        CancellationToken cancellationToken = default);

    List<string> GenerateFrameGCode(
        Rect2D bounds,
        MachineProfile profile,
        OriginMode originMode,
        AnchorPoint jobAnchor);
}
