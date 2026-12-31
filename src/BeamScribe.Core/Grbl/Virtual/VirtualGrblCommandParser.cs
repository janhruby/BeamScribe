using System.Globalization;
using System.Text.RegularExpressions;

namespace BeamScribe.Core.Grbl;

internal static partial class VirtualGrblCommandParser
{
    public static bool HasG90(string cmd) => G90Regex().IsMatch(cmd);
    public static bool HasG91(string cmd) => G91Regex().IsMatch(cmd);
    public static bool HasM3(string cmd) => M3Regex().IsMatch(cmd);
    public static bool HasM4(string cmd) => M4Regex().IsMatch(cmd);
    public static bool HasM5(string cmd) => M5Regex().IsMatch(cmd);
    public static bool HasM7(string cmd) => M7Regex().IsMatch(cmd);
    public static bool HasM8(string cmd) => M8Regex().IsMatch(cmd);
    public static bool HasM9(string cmd) => M9Regex().IsMatch(cmd);
    public static bool HasG0(string cmd) => G0Regex().IsMatch(cmd);
    public static bool HasG1(string cmd) => G1Regex().IsMatch(cmd);
    public static bool HasJogG90(string body) => JogG90Regex().IsMatch(body);
    public static bool HasJogG91(string body) => JogG91Regex().IsMatch(body);

    public static bool TryGetWord(string cmd, char letter, out double value)
    {
        value = 0;
        Regex? regex = char.ToUpperInvariant(letter) switch
        {
            'X' => WordXRegex(),
            'Y' => WordYRegex(),
            'F' => WordFRegex(),
            'S' => WordSRegex(),
            _ => null
        };
        if (regex is null) return false;
        Match m = regex.Match(cmd);
        return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    [GeneratedRegex(@"(?:^|[^A-Z0-9])G90(?![0-9])", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex G90Regex();

    [GeneratedRegex(@"(?:^|[^A-Z0-9])G91(?![0-9])", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex G91Regex();

    [GeneratedRegex(@"(?:^|[^A-Z0-9])M3(?![0-9])", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex M3Regex();

    [GeneratedRegex(@"(?:^|[^A-Z0-9])M4(?![0-9])", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex M4Regex();

    [GeneratedRegex(@"(?:^|[^A-Z0-9])M5(?![0-9])", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex M5Regex();

    [GeneratedRegex(@"(?:^|[^A-Z0-9])M7(?![0-9])", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex M7Regex();

    [GeneratedRegex(@"(?:^|[^A-Z0-9])M8(?![0-9])", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex M8Regex();

    [GeneratedRegex(@"(?:^|[^A-Z0-9])M9(?![0-9])", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex M9Regex();

    [GeneratedRegex(@"(?:^|[^A-Z0-9])G0(?![0-9])", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex G0Regex();

    [GeneratedRegex(@"(?:^|[^A-Z0-9])G1(?![0-9])", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex G1Regex();

    [GeneratedRegex(@"\bG90\b", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex JogG90Regex();

    [GeneratedRegex(@"\bG91\b", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex JogG91Regex();

    [GeneratedRegex(@"X\s*([+-]?(?:\d+\.?\d*|\.\d+))", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex WordXRegex();

    [GeneratedRegex(@"Y\s*([+-]?(?:\d+\.?\d*|\.\d+))", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex WordYRegex();

    [GeneratedRegex(@"F\s*([+-]?(?:\d+\.?\d*|\.\d+))", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex WordFRegex();

    [GeneratedRegex(@"S\s*([+-]?(?:\d+\.?\d*|\.\d+))", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex WordSRegex();
}
