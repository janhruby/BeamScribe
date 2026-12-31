namespace BeamScribe.Core.Grbl;

internal sealed record SerialWriteChannel(
    Func<bool> IsOpen,
    Func<Stream> GetBaseStream,
    Action DiscardOutBuffer,
    Action<byte[], int, int> WriteSync,
    Action? Close);
