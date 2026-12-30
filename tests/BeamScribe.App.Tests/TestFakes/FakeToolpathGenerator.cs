using BeamScribe.Core.Models;
using BeamScribe.Core.Toolpath;

namespace BeamScribe.App.Tests.TestFakes;

internal sealed class FakeToolpathGenerator : IToolpathGenerator
{
    private readonly ToolpathGenerator _inner = new();

    public Func<LaserDocument, MachineProfile, CancellationToken, ToolpathJob>? GenerateHandler { get; set; }

    public ToolpathJob Generate(LaserDocument document, MachineProfile machine, CancellationToken cancellationToken = default) =>
        GenerateHandler is not null ? GenerateHandler(document, machine, cancellationToken) : _inner.Generate(document, machine, cancellationToken);
}
