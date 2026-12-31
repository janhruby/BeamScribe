namespace BeamScribe.Core.Models;

public enum OriginMode
{
    AbsoluteCoords,
    CurrentPosition,
    UserOrigin
}

public enum LaserCommandMode
{
    M4Dynamic,
    M3Constant
}

public enum GrblStreamingMode
{
    Synchronous,
    Buffered
}
