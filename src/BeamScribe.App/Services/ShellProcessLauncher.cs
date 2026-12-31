using System.Diagnostics;

namespace BeamScribe.App.Services;

public sealed class ShellProcessLauncher : IExternalProcessLauncher
{
    public void OpenUri(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        Process.Start(new ProcessStartInfo
        {
            FileName = uri.AbsoluteUri,
            UseShellExecute = true
        });
    }
}
