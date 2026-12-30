using System.Text;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Toolpath;

internal static class GCodeSafetyAndAccessories
{
    public static void AppendJobStartGCodeWithSafetyFraming(List<string> lines, string? gcode)
    {
        var customLines = ExtractSafeCustomGCodeLines(gcode);
        lines.AddRange(customLines);

        // Guarantee millimeter mode (G21) and laser-off (M5) after JobStartGCode and before any motion.
        // Avoid duplicating G21/M5 when the custom start block already ends with G21 followed by M5.
        var nonCommentStart = customLines
            .Select(MachineProfileLimits.StripGCodeComments)
            .Where(s => !string.IsNullOrEmpty(s))
            .ToList();

        bool endsWithG21ThenM5 = nonCommentStart.Count >= 2 &&
            IsExactCommand(nonCommentStart[^2], "G21") &&
            IsExactCommand(nonCommentStart[^1], "M5");

        if (!endsWithG21ThenM5)
        {
            lines.Add("G21");
            lines.Add("M5");
        }
    }

    public static List<string> ExtractSafeCustomGCodeLines(string? gcode)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(gcode))
        {
            return result;
        }

        using var reader = new StringReader(gcode);
        while (reader.ReadLine() is { } rawLine)
        {
            var sb = new StringBuilder(rawLine.Length);
            for (int i = 0; i < rawLine.Length; i++)
            {
                char c = rawLine[i];
                if (c == '\0') continue;
                sb.Append(char.IsControl(c) ? ' ' : c);
            }

            string cleaned = sb.ToString().Trim();
            if (!string.IsNullOrEmpty(cleaned) && !MachineProfileLimits.IsProhibitedCustomGCodeLine(cleaned))
            {
                result.Add(cleaned);
            }
        }

        return result;
    }

    public static void EmitAirAssistTransition(List<string> lines, AirAssistMode current, AirAssistMode target)
    {
        bool hadM7 = current is AirAssistMode.M7Mist or AirAssistMode.M7AndM8;
        bool hadM8 = current is AirAssistMode.M8Flood or AirAssistMode.M7AndM8;
        bool wantM7 = target is AirAssistMode.M7Mist or AirAssistMode.M7AndM8;
        bool wantM8 = target is AirAssistMode.M8Flood or AirAssistMode.M7AndM8;

        // In GRBL 1.1, M9 disables both M7 and M8 simultaneously.
        if ((hadM7 && !wantM7) || (hadM8 && !wantM8))
        {
            lines.Add("M9");
            hadM7 = false;
            hadM8 = false;
        }

        if (wantM7 && !hadM7) lines.Add("M7");
        if (wantM8 && !hadM8) lines.Add("M8");
    }

    private static bool IsExactCommand(string strippedLine, string expectedCommand) =>
        string.Equals(strippedLine.Trim(), expectedCommand, StringComparison.OrdinalIgnoreCase);
}
