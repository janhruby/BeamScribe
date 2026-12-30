using System.Globalization;

namespace BeamScribe.Core.Toolpath;

internal static class GCodeWordFormatter
{
    public static bool TryFormatWord(char axis, double value, bool compactMode, Span<char> destination, out int charsWritten)
    {
        if (destination.Length < 2)
        {
            charsWritten = 0;
            return false;
        }

        double threshold = compactMode ? 0.005 : 0.0005;
        if (Math.Abs(value) < threshold)
        {
            value = 0;
        }

        destination[0] = axis;
        ReadOnlySpan<char> format = compactMode ? "0.##" : "0.###";
        if (!value.TryFormat(destination[1..], out int written, format, CultureInfo.InvariantCulture))
        {
            charsWritten = 0;
            return false;
        }

        charsWritten = written + 1;
        return true;
    }

    public static bool TryAppendWord(Span<char> destination, ref int pos, char axis, double value, bool compactMode)
    {
        if (!TryFormatWord(axis, value, compactMode, destination[pos..], out int written))
        {
            return false;
        }
        pos += written;
        return true;
    }

    public static string FormatWordFallback(char axis, double value, bool compactMode)
    {
        double threshold = compactMode ? 0.005 : 0.0005;
        if (Math.Abs(value) < threshold)
        {
            value = 0;
        }

        return string.Concat(axis.ToString(), value.ToString(compactMode ? "0.##" : "0.###", CultureInfo.InvariantCulture));
    }

    public static void CopyToBuffer(ReadOnlySpan<char> source, ref char[] buffer, out int length)
    {
        if (buffer.Length < source.Length)
        {
            buffer = new char[source.Length];
        }
        source.CopyTo(buffer);
        length = source.Length;
    }

    public static bool TryAppend(Span<char> destination, ref int pos, char value)
    {
        if (pos >= destination.Length) return false;
        destination[pos++] = value;
        return true;
    }

    public static bool TryAppend(Span<char> destination, ref int pos, ReadOnlySpan<char> value)
    {
        if (pos + value.Length > destination.Length) return false;
        value.CopyTo(destination[pos..]);
        pos += value.Length;
        return true;
    }

    public static bool TryAppendDouble(Span<char> destination, ref int pos, double value)
    {
        if (!value.TryFormat(destination[pos..], out int written, default, CultureInfo.InvariantCulture)) return false;
        pos += written;
        return true;
    }

    public static bool TryAppendInt(Span<char> destination, ref int pos, int value)
    {
        if (!value.TryFormat(destination[pos..], out int written, default, CultureInfo.InvariantCulture)) return false;
        pos += written;
        return true;
    }

    public static string SanitizeComment(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        Span<char> buf = stackalloc char[value.Length];
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            buf[i] = c == '\r' || c == '\n' || char.IsControl(c) ? ' ' : c;
        }
        return new string(buf).Trim();
    }
}
