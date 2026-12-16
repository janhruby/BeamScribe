using BeamScribe.Core.Versioning;
using Xunit;

namespace BeamScribe.Core.Tests;

public class AppVersionComparerTests
{
    [Theory]
    [InlineData("v0.2.0", "0.2.0")]
    [InlineData("V1.2.3+sha123", "1.2.3")]
    [InlineData(" 0.3.0 ", "0.3.0")]
    [InlineData(null, "")]
    public void Normalize_StripsPrefixAndBuildMetadata(string? input, string expected)
    {
        Assert.Equal(expected, AppVersionComparer.Normalize(input));
    }

    [Theory]
    [InlineData("0.1.0", "0.2.0", true)]
    [InlineData("v0.2.0", "v0.10.0", true)]
    [InlineData("0.2.0", "0.2.0", false)]
    [InlineData("0.2.0", "0.1.9", false)]
    [InlineData("0.2.0-beta.1", "0.2.0", true)]
    [InlineData("0.2.0", "0.2.0-beta.1", false)]
    [InlineData("0.2.0-alpha.1", "0.2.0-beta.1", true)]
    [InlineData("0.2.0+abc", "0.2.1", true)]
    [InlineData(null, "0.2.0", false)]
    [InlineData("0.2.0", "", false)]
    [InlineData("invalid", "0.2.0", false)]
    public void IsNewerVersion_ComparesSemVerCorrectly(string? current, string? candidate, bool expected)
    {
        Assert.Equal(expected, AppVersionComparer.IsNewerVersion(current, candidate));
    }
}
