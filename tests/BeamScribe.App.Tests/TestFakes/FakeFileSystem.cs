using System.IO;
using BeamScribe.App.Services;

namespace BeamScribe.App.Tests.TestFakes;

internal sealed class FakeFileSystem : IFileSystem
{
    public Func<string, bool>? FileExistsHandler { get; set; }
    public Func<string, long>? GetFileLengthHandler { get; set; }
    public Func<string, Task<string>>? ReadAllTextAsyncHandler { get; set; }
    public Func<string, string, Task>? WriteAllTextAsyncHandler { get; set; }
    public Func<string, IEnumerable<string>, Task>? WriteAllLinesAsyncHandler { get; set; }

    public bool FileExists(string path) =>
        FileExistsHandler is not null ? FileExistsHandler(path) : File.Exists(path);

    public long GetFileLength(string path) =>
        GetFileLengthHandler is not null ? GetFileLengthHandler(path) : new FileInfo(path).Length;

    public Task<string> ReadAllTextAsync(string path, CancellationToken ct = default) =>
        ReadAllTextAsyncHandler is not null ? ReadAllTextAsyncHandler(path) : File.ReadAllTextAsync(path, ct);

    public Task WriteAllTextAsync(string path, string contents, CancellationToken ct = default) =>
        WriteAllTextAsyncHandler is not null ? WriteAllTextAsyncHandler(path, contents) : File.WriteAllTextAsync(path, contents, ct);

    public Task WriteAllLinesAsync(string path, IEnumerable<string> lines, CancellationToken ct = default) =>
        WriteAllLinesAsyncHandler is not null ? WriteAllLinesAsyncHandler(path, lines) : File.WriteAllLinesAsync(path, lines, ct);
}
