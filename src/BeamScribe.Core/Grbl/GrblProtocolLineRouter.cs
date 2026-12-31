namespace BeamScribe.Core.Grbl;

internal sealed class GrblProtocolLineRouter(
    GrblStatusParser statusParser,
    Action<GrblStatus> onStatusParsed,
    Action onOkReceived,
    Action<string> onErrorOrAlarm,
    Action<string> onUnexpectedReset,
    Func<bool> isActiveJobOrWait,
    Action<LogDirection, string> log)
{
    public void RouteLine(string line)
    {
        string trimmed = line.Trim();
        if (string.IsNullOrEmpty(trimmed)) return;

        if (statusParser.TryParse(trimmed, out var status))
        {
            onStatusParsed(status);
            return;
        }

        if (trimmed.StartsWith('<'))
        {
            int end = trimmed.IndexOf('>');
            if (end > 0 && statusParser.TryParse(trimmed[..(end + 1)], out var splitStatus))
            {
                onStatusParsed(splitStatus);
                string rest = trimmed[(end + 1)..].Trim();
                if (string.IsNullOrEmpty(rest)) return;
                trimmed = rest;
            }
        }
        else if (trimmed.StartsWith("ok", StringComparison.OrdinalIgnoreCase))
        {
            int angle = trimmed.IndexOf('<');
            if (angle >= 2 && trimmed[..angle].Trim().Equals("ok", StringComparison.OrdinalIgnoreCase))
            {
                log(LogDirection.Rx, "ok");
                onOkReceived();
                string rest = trimmed[angle..].Trim();
                if (statusParser.TryParse(rest, out var trailingStatus))
                {
                    onStatusParsed(trailingStatus);
                }
                return;
            }
        }

        log(LogDirection.Rx, trimmed);

        if (trimmed.Equals("ok", StringComparison.OrdinalIgnoreCase))
        {
            onOkReceived();
            return;
        }

        if (isActiveJobOrWait() && trimmed.StartsWith("Grbl ", StringComparison.OrdinalIgnoreCase))
        {
            onUnexpectedReset($"Controller reset unexpectedly during job ({trimmed}).");
            return;
        }

        if (trimmed.StartsWith("error:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("ALARM:", StringComparison.OrdinalIgnoreCase))
        {
            onErrorOrAlarm(GrblErrorCatalog.Describe(trimmed));
        }
    }

    public static string StripComments(string raw)
    {
        string s = raw.Trim();
        int semi = s.IndexOf(';');
        if (semi >= 0) s = s[..semi].Trim();
        while (true)
        {
            int p1 = s.IndexOf('(');
            if (p1 < 0) break;
            int p2 = s.IndexOf(')', p1);
            if (p2 < 0) break;
            s = (s[..p1] + s[(p2 + 1)..]).Trim();
        }
        return s;
    }
}
