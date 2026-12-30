using BeamScribe.App.Services;

namespace BeamScribe.App.Tests.TestFakes;

internal sealed class FakeExternalProcessLauncher : IExternalProcessLauncher
{
    public List<Uri> OpenedUris { get; } = new();
    public Action<Uri>? OnOpenUri { get; set; }

    public void OpenUri(Uri uri)
    {
        OpenedUris.Add(uri);
        OnOpenUri?.Invoke(uri);
    }
}
