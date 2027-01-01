using System.Globalization;
using System.Text;

namespace BeamScribe.Core.Models;

public static class CustomGCodePolicy
{
    public const string DefaultJobStartGCode = "G21\nM5";
    public const string DefaultJobEndGCode = "M2";
    public const int MaxCustomGCodeLength = 4_000;

    public static bool TryValidateCustomGCode(string? value, string fieldLabel, out string? errorMessage)
    {
        if (string.IsNullOrEmpty(value))
        {
            errorMessage = null;
            return true;
        }

        if (value.Contains('\0'))
        {
            errorMessage = $"{fieldLabel} cannot contain null characters.";
            return false;
        }

        if (value.Length > MaxCustomGCodeLength)
        {
            errorMessage = $"{fieldLabel} must be at most {MaxCustomGCodeLength} characters.";
            return false;
        }

        using var reader = new StringReader(value);
        int lineNumber = 0;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            if (TryGetProhibitedCustomGCodeReason(line, out string? reason))
            {
                errorMessage = $"{fieldLabel} line {lineNumber}: {reason}";
                return false;
            }
        }

        errorMessage = null;
        return true;
    }

    public static bool IsProhibitedCustomGCodeLine(string? line) =>
        TryGetProhibitedCustomGCodeReason(line, out _);

    public static bool TryGetProhibitedCustomGCodeReason(string? line, out string? reason)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            reason = null;
            return false;
        }

        string stripped = GCodeCommentStripper.Strip(line, out bool hasNestedParenthesis, out bool hasUnclosedParenthesis);
        if (hasNestedParenthesis)
        {
            reason = "Nested '(' inside parenthesized G-code comments is not allowed in custom G-code.";
            return true;
        }

        if (hasUnclosedParenthesis)
        {
            reason = "Unclosed '(' in parenthesized G-code comments is not allowed in custom G-code.";
            return true;
        }

        if (string.IsNullOrWhiteSpace(stripped))
        {
            reason = null;
            return false;
        }

        if (stripped.Contains('$'))
        {
            reason = "GRBL system/settings commands starting with '$' are not allowed in custom G-code.";
            return true;
        }

        var compactBuilder = new StringBuilder(stripped.Length);
        for (int i = 0; i < stripped.Length; i++)
        {
            char c = stripped[i];
            if (!char.IsWhiteSpace(c))
            {
                compactBuilder.Append(char.ToUpperInvariant(c));
            }
        }

        string compact = compactBuilder.ToString();
        int idx = 0;
        while (idx < compact.Length)
        {
            char wordLetter = compact[idx];
            if (wordLetter is < 'A' or > 'Z')
            {
                idx++;
                continue;
            }

            idx++;
            int numStart = idx;
            if (idx < compact.Length && compact[idx] is '+' or '-')
            {
                idx++;
            }

            bool hasDot = false;
            bool hasDigit = false;
            while (idx < compact.Length)
            {
                char ch = compact[idx];
                if (ch is >= '0' and <= '9')
                {
                    hasDigit = true;
                    idx++;
                }
                else if (ch == '.' && !hasDot)
                {
                    hasDot = true;
                    idx++;
                }
                else
                {
                    break;
                }
            }

            if (!hasDigit)
            {
                continue;
            }

            if (!double.TryParse(
                    compact.AsSpan(numStart, idx - numStart),
                    NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,
                    out double wordValue))
            {
                continue;
            }

            if (double.IsFinite(wordValue))
            {
                double truncated = Math.Truncate(wordValue);
                if (wordLetter == 'G' && truncated == 20.0)
                {
                    reason = "Inch-mode override (G20) is not allowed in custom G-code; BeamScribe emits millimeters (G21).";
                    return true;
                }

                if (wordLetter == 'M' && truncated is 3.0 or 4.0)
                {
                    reason = "Laser/spindle firing commands (M3/M4) are not allowed in custom G-code.";
                    return true;
                }
            }

            if (wordLetter == 'S' && Math.Abs(wordValue) > 1e-9)
            {
                reason = "Nonzero laser/spindle power (S) words are not allowed in custom G-code.";
                return true;
            }
        }

        reason = null;
        return false;
    }

    public static string StripGCodeComments(string line) =>
        GCodeCommentStripper.Strip(line);

    public static bool IsNonDefaultJobStartGCode(string? value) =>
        IsNonDefaultCustomGCode(value, DefaultJobStartGCode);

    public static bool IsNonDefaultJobEndGCode(string? value) =>
        IsNonDefaultCustomGCode(value, DefaultJobEndGCode);

    public static bool HasNonDefaultCustomGCode(MachineProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return IsNonDefaultJobStartGCode(profile.JobStartGCode) || IsNonDefaultJobEndGCode(profile.JobEndGCode);
    }

    public static string SanitizeCustomGCode(string? value, string defaultValue)
    {
        if (value is null)
        {
            return defaultValue;
        }

        var sb = new StringBuilder(Math.Min(value.Length, MaxCustomGCodeLength));
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\r')
            {
                if (i + 1 < value.Length && value[i + 1] == '\n')
                {
                    i++;
                }
                sb.Append('\n');
            }
            else if (c == '\n' || c == '\t' || !char.IsControl(c))
            {
                sb.Append(c);
            }

            if (sb.Length >= MaxCustomGCodeLength)
            {
                break;
            }
        }

        string normalized = sb.ToString();
        if (normalized.Length == 0)
        {
            return string.Empty;
        }

        string[] rawLines = normalized.Split('\n');
        var safeLines = new List<string>(rawLines.Length);
        for (int i = 0; i < rawLines.Length; i++)
        {
            if (!IsProhibitedCustomGCodeLine(rawLines[i]))
            {
                safeLines.Add(rawLines[i]);
            }
        }

        return string.Join('\n', safeLines);
    }

    private static bool IsNonDefaultCustomGCode(string? value, string defaultValue)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        string normalizedValue = NormalizeForComparison(value);
        if (string.IsNullOrEmpty(normalizedValue))
        {
            return false;
        }

        return !string.Equals(normalizedValue, NormalizeForComparison(defaultValue), StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeForComparison(string value)
    {
        var lines = new List<string>();
        using var reader = new StringReader(value);
        while (reader.ReadLine() is { } line)
        {
            string trimmed = line.Trim();
            if (!string.IsNullOrEmpty(trimmed))
            {
                lines.Add(trimmed);
            }
        }

        return string.Join('\n', lines);
    }
}
