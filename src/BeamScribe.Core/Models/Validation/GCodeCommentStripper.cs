using System.Text;

namespace BeamScribe.Core.Models;

/// <summary>
/// Shared GRBL 1.1-compliant G-code comment stripper.
/// Parenthesized comments are parsed non-nested (from '(' to the next ')'), and ';' comments
/// run to end-of-line only when encountered outside a parenthesized comment.
/// </summary>
public static class GCodeCommentStripper
{
    public static string Strip(string? line) =>
        Strip(line, out _, out _);

    public static string Strip(string? line, out bool hasNestedParenthesis, out bool hasUnclosedParenthesis)
    {
        hasNestedParenthesis = false;
        hasUnclosedParenthesis = false;

        if (string.IsNullOrEmpty(line))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(line.Length);
        bool inParenComment = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (inParenComment)
            {
                if (c == ')')
                {
                    inParenComment = false;
                }
                else if (c == '(')
                {
                    hasNestedParenthesis = true;
                }

                continue;
            }

            if (c == ';')
            {
                break;
            }

            if (c == '(')
            {
                inParenComment = true;
                continue;
            }

            sb.Append(c);
        }

        if (inParenComment)
        {
            hasUnclosedParenthesis = true;
        }

        return sb.ToString().Trim();
    }
}
