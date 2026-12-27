using System.Globalization;
using BeamScribe.Core.Import;

namespace BeamScribe.Core.Tests;

public class ColorLayerMapperTests
{
    [Theory]
    [InlineData("th-TH", "rgb(255, 0, 128)", "#FF0080")]
    [InlineData("ar-SA", "rgb(16, 32, 48)", "#102030")]
    [InlineData("tr-TR", "RGB(0, 128, 255)", "#0080FF")]
    [InlineData("ar-SA", "rgb(300, -5, 16)", "#FF0010")]
    [InlineData("tr-TR", "rgb(1, 2)", null)]
    [InlineData("th-TH", "rgb(a, b, c)", null)]
    public void NormalizeHex_RgbParsing_IsDeterministicAcrossLocales(string cultureName, string input, string? expected)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            string? actual = ColorLayerMapper.NormalizeHex(input);
            Assert.Equal(expected, actual);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }
}
