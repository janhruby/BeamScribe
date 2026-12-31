using System.Globalization;

namespace BeamScribe.Core.Grbl;

public sealed class GrblStatusParser
{
    private Position3D _lastWco;
    private Position3D _lastMachinePos;
    private Position3D _lastWorkPos;
    private bool _lastMistCoolantActive;
    private bool _lastFloodCoolantActive;

    public bool TryParse(string line, out GrblStatus status)
    {
        status = default!;
        if (string.IsNullOrWhiteSpace(line)) return false;
        string trimmed = line.Trim();
        if (!trimmed.StartsWith('<') || !trimmed.EndsWith('>')) return false;

        string inner = trimmed[1..^1];
        var parts = inner.Split('|');
        if (parts.Length == 0) return false;

        var state = ParseState(parts[0]);
        bool hasMpos = false;
        bool hasWpos = false;
        bool hasAccessory = false;
        bool hasOverride = false;
        double feed = 0;
        int spindle = 0;

        for (int i = 1; i < parts.Length; i++)
        {
            string field = parts[i];
            if (field.StartsWith("MPos:", StringComparison.OrdinalIgnoreCase) &&
                TryParseVec3(field.AsSpan(5), out var mpos))
            {
                _lastMachinePos = mpos;
                hasMpos = true;
            }
            else if (field.StartsWith("WPos:", StringComparison.OrdinalIgnoreCase) &&
                     TryParseVec3(field.AsSpan(5), out var wpos))
            {
                _lastWorkPos = wpos;
                hasWpos = true;
            }
            else if (field.StartsWith("WCO:", StringComparison.OrdinalIgnoreCase) &&
                     TryParseVec3(field.AsSpan(4), out var wco))
            {
                _lastWco = wco;
            }
            else if (field.StartsWith("FS:", StringComparison.OrdinalIgnoreCase))
            {
                var fs = field[3..].Split(',');
                if (fs.Length >= 1) double.TryParse(fs[0], NumberStyles.Float, CultureInfo.InvariantCulture, out feed);
                if (fs.Length >= 2) int.TryParse(fs[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out spindle);
            }
            else if (field.StartsWith("F:", StringComparison.OrdinalIgnoreCase))
            {
                double.TryParse(field[2..], NumberStyles.Float, CultureInfo.InvariantCulture, out feed);
            }
            else if (field.StartsWith("Ov:", StringComparison.OrdinalIgnoreCase))
            {
                hasOverride = true;
            }
            else if (field.StartsWith("A:", StringComparison.OrdinalIgnoreCase))
            {
                hasAccessory = true;
                ReadOnlySpan<char> flags = field.AsSpan(2);
                _lastMistCoolantActive = flags.Contains('M') || flags.Contains('m');
                _lastFloodCoolantActive = flags.Contains('F') || flags.Contains('f');
            }
        }

        if (!hasAccessory && hasOverride)
        {
            _lastMistCoolantActive = false;
            _lastFloodCoolantActive = false;
        }

        if (hasMpos && !hasWpos)
        {
            _lastWorkPos = new Position3D(
                _lastMachinePos.X - _lastWco.X,
                _lastMachinePos.Y - _lastWco.Y,
                _lastMachinePos.Z - _lastWco.Z);
        }
        else if (hasWpos && !hasMpos)
        {
            _lastMachinePos = new Position3D(
                _lastWorkPos.X + _lastWco.X,
                _lastWorkPos.Y + _lastWco.Y,
                _lastWorkPos.Z + _lastWco.Z);
        }

        status = new GrblStatus(
            state,
            _lastMachinePos,
            _lastWorkPos,
            _lastWco,
            feed,
            spindle,
            _lastMistCoolantActive,
            _lastFloodCoolantActive);
        return true;
    }

    private static GrblState ParseState(string raw)
    {
        int colon = raw.IndexOf(':');
        string name = colon > 0 ? raw[..colon] : raw;
        return name.ToLowerInvariant() switch
        {
            "idle" => GrblState.Idle,
            "run" => GrblState.Run,
            "hold" => GrblState.Hold,
            "jog" => GrblState.Jog,
            "alarm" => GrblState.Alarm,
            "door" => GrblState.Door,
            "check" => GrblState.Check,
            "home" => GrblState.Home,
            "sleep" => GrblState.Sleep,
            _ => GrblState.Unknown
        };
    }

    private static bool TryParseVec3(ReadOnlySpan<char> span, out Position3D pos)
    {
        pos = default;
        int firstComma = span.IndexOf(',');
        if (firstComma < 0) return false;
        ReadOnlySpan<char> rest = span[(firstComma + 1)..];
        int secondComma = rest.IndexOf(',');
        if (secondComma < 0) return false;
        ReadOnlySpan<char> tail = rest[(secondComma + 1)..];
        int thirdComma = tail.IndexOf(',');
        ReadOnlySpan<char> zSpan = thirdComma >= 0 ? tail[..thirdComma] : tail;

        if (double.TryParse(span[..firstComma], NumberStyles.Float, CultureInfo.InvariantCulture, out double x) &&
            double.TryParse(rest[..secondComma], NumberStyles.Float, CultureInfo.InvariantCulture, out double y) &&
            double.TryParse(zSpan, NumberStyles.Float, CultureInfo.InvariantCulture, out double z))
        {
            pos = new Position3D(x, y, z);
            return true;
        }
        return false;
    }
}
