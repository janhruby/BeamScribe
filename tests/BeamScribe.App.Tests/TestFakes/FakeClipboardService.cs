using BeamScribe.App.Services;

namespace BeamScribe.App.Tests.TestFakes;

internal sealed class FakeClipboardService : IClipboardService
{
    public string? LastText { get; private set; }
    public int SetTextCallCount { get; private set; }

    public void SetText(string text)
    {
        LastText = text;
        SetTextCallCount++;
    }
}
