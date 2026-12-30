using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Toolpath;

public sealed class GCodeEmitterService : IGCodeEmitter
{
    public List<string> Emit(
        ToolpathJob job,
        MachineProfile profile,
        OriginMode originMode,
        AnchorPoint jobAnchor,
        CancellationToken cancellationToken = default) =>
        GCodeEmitter.Emit(job, profile, originMode, jobAnchor, cancellationToken);

    public List<string> GenerateFrameGCode(
        Rect2D bounds,
        MachineProfile profile,
        OriginMode originMode,
        AnchorPoint jobAnchor) =>
        GCodeEmitter.GenerateFrameGCode(bounds, profile, originMode, jobAnchor);
}
