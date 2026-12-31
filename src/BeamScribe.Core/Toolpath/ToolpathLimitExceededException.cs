namespace BeamScribe.Core.Toolpath;

public sealed class ToolpathLimitExceededException(string limitName, string message) : InvalidOperationException(message)
{
    public string LimitName { get; } = limitName;
}
