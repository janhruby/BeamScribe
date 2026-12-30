using System.IO;

namespace BeamScribe.App.Services;

public sealed class PhysicalFileSystem : IFileSystem
{
    public bool FileExists(string path) => File.Exists(path);
    public long GetFileLength(string path) => new FileInfo(path).Length;

    public Task<string> ReadAllTextAsync(string path, CancellationToken cancellationToken = default) =>
        File.ReadAllTextAsync(path, cancellationToken);

    public Task WriteAllTextAsync(string path, string content, CancellationToken cancellationToken = default) =>
        File.WriteAllTextAsync(path, content, cancellationToken);

    public Task WriteAllLinesAsync(string path, IEnumerable<string> lines, CancellationToken cancellationToken = default) =>
        File.WriteAllLinesAsync(path, lines, cancellationToken);
}
