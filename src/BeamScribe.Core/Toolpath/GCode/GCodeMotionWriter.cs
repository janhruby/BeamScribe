using System.Globalization;
using System.Text;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Toolpath;

internal sealed class GCodeMotionWriter(
    List<string> lines,
    OriginMode originMode,
    Point2D anchorPt,
    bool compactMode = false)
{
    private readonly double _shiftX = originMode == OriginMode.UserOrigin ? anchorPt.X : 0.0;
    private readonly double _shiftY = originMode == OriginMode.UserOrigin ? anchorPt.Y : 0.0;

    private double _emittedX;
    private double _emittedY;
    private Point2D? _absHead;
    private char[] _lastAbsXBuf = compactMode ? new char[32] : [];
    private int _lastAbsXLen;
    private char[] _lastAbsYBuf = compactMode ? new char[32] : [];
    private int _lastAbsYLen;
    private string? _lastMotionCode;
    private double? _currentFeed;
    private int _currentS;

    public void WriteModeHeader()
    {
        if (originMode == OriginMode.CurrentPosition)
        {
            lines.Add("; Relative positioning from current laser head");
            lines.Add("G91");
        }
        else
        {
            lines.Add("; Absolute positioning");
            lines.Add("G90");
        }
    }

    public void WriteModeFooter()
    {
        if (originMode == OriginMode.CurrentPosition)
        {
            lines.Add("G90");
        }
    }

    public void SetModalPower(int powerS) => _currentS = powerS;

    public void EnsureLaserOffBeforeStop()
    {
        if (_currentS != 0)
        {
            lines.Add("G1 S0");
            _currentS = 0;
            _lastMotionCode = "G1";
        }
    }

    public void MoveTo(
        Point2D worldTarget,
        bool isTravel,
        double feedRate,
        int powerS,
        bool emitPowerWord = true,
        bool alwaysEmitFeed = false)
    {
        if (originMode == OriginMode.CurrentPosition)
        {
            int decimals = compactMode ? 2 : 3;
            double dx = Math.Round(worldTarget.X - anchorPt.X - _emittedX, decimals);
            double dy = Math.Round(worldTarget.Y - anchorPt.Y - _emittedY, decimals);

            if (Math.Abs(dx) < 0.0005 && Math.Abs(dy) < 0.0005) return;

            Span<char> xBuf = stackalloc char[48];
            Span<char> yBuf = stackalloc char[48];
            ReadOnlySpan<char> xWord = GCodeWordFormatter.TryFormatWord('X', dx, compactMode, xBuf, out int xLen)
                ? xBuf[..xLen]
                : GCodeWordFormatter.FormatWordFallback('X', dx, compactMode).AsSpan();
            ReadOnlySpan<char> yWord = GCodeWordFormatter.TryFormatWord('Y', dy, compactMode, yBuf, out int yLen)
                ? yBuf[..yLen]
                : GCodeWordFormatter.FormatWordFallback('Y', dy, compactMode).AsSpan();

            EmitSegment(xWord, yWord, isTravel, feedRate, powerS, emitPowerWord, alwaysEmitFeed);
            _emittedX += dx;
            _emittedY += dy;
            return;
        }

        double x = worldTarget.X - _shiftX;
        double y = worldTarget.Y - _shiftY;
        var target = new Point2D(x, y);

        if (_absHead.HasValue && _absHead.Value.DistanceTo(target) <= 0.002) return;

        Span<char> axBuf = stackalloc char[48];
        Span<char> ayBuf = stackalloc char[48];
        ReadOnlySpan<char> axWord = GCodeWordFormatter.TryFormatWord('X', x, compactMode, axBuf, out int axLen)
            ? axBuf[..axLen]
            : GCodeWordFormatter.FormatWordFallback('X', x, compactMode).AsSpan();
        ReadOnlySpan<char> ayWord = GCodeWordFormatter.TryFormatWord('Y', y, compactMode, ayBuf, out int ayLen)
            ? ayBuf[..ayLen]
            : GCodeWordFormatter.FormatWordFallback('Y', y, compactMode).AsSpan();

        if (compactMode && _absHead.HasValue &&
            axWord.SequenceEqual(_lastAbsXBuf.AsSpan(0, _lastAbsXLen)) &&
            ayWord.SequenceEqual(_lastAbsYBuf.AsSpan(0, _lastAbsYLen)))
        {
            return;
        }

        EmitSegment(axWord, ayWord, isTravel, feedRate, powerS, emitPowerWord, alwaysEmitFeed);
        _absHead = target;
        if (compactMode)
        {
            GCodeWordFormatter.CopyToBuffer(axWord, ref _lastAbsXBuf, out _lastAbsXLen);
            GCodeWordFormatter.CopyToBuffer(ayWord, ref _lastAbsYBuf, out _lastAbsYLen);
        }
    }

    public void ReturnToRelativeStart()
    {
        if (originMode != OriginMode.CurrentPosition) return;

        int decimals = compactMode ? 2 : 3;
        double backX = Math.Round(-_emittedX, decimals);
        double backY = Math.Round(-_emittedY, decimals);
        if (Math.Abs(backX) < 0.0005 && Math.Abs(backY) < 0.0005) return;

        Span<char> lineBuf = stackalloc char[128];
        int pos = 0;
        if (GCodeWordFormatter.TryAppend(lineBuf, ref pos, "G0 ") &&
            GCodeWordFormatter.TryAppendWord(lineBuf, ref pos, 'X', backX, compactMode) &&
            GCodeWordFormatter.TryAppend(lineBuf, ref pos, ' ') &&
            GCodeWordFormatter.TryAppendWord(lineBuf, ref pos, 'Y', backY, compactMode))
        {
            lines.Add(new string(lineBuf[..pos]));
        }
        else
        {
            var sb = new StringBuilder(64);
            sb.Append("G0 ")
                .Append(GCodeWordFormatter.FormatWordFallback('X', backX, compactMode))
                .Append(' ')
                .Append(GCodeWordFormatter.FormatWordFallback('Y', backY, compactMode));
            lines.Add(sb.ToString());
        }
        _lastMotionCode = "G0";
    }

    private void EmitSegment(
        ReadOnlySpan<char> xWord,
        ReadOnlySpan<char> yWord,
        bool isTravel,
        double feedRate,
        int powerS,
        bool emitPowerWord,
        bool alwaysEmitFeed)
    {
        if (isTravel)
        {
            bool emitZeroPower = _currentS != 0;
            if (emitZeroPower) _currentS = 0;

            Span<char> travelBuf = stackalloc char[128];
            int travelPos = 0;
            if (GCodeWordFormatter.TryAppend(travelBuf, ref travelPos, "G0 ") &&
                GCodeWordFormatter.TryAppend(travelBuf, ref travelPos, xWord) &&
                GCodeWordFormatter.TryAppend(travelBuf, ref travelPos, ' ') &&
                GCodeWordFormatter.TryAppend(travelBuf, ref travelPos, yWord) &&
                (!emitZeroPower || GCodeWordFormatter.TryAppend(travelBuf, ref travelPos, " S0")))
            {
                lines.Add(new string(travelBuf[..travelPos]));
            }
            else
            {
                var sb = new StringBuilder(xWord.Length + yWord.Length + 8);
                sb.Append("G0 ").Append(xWord).Append(' ').Append(yWord);
                if (emitZeroPower) sb.Append(" S0");
                lines.Add(sb.ToString());
            }

            _lastMotionCode = "G0";
            return;
        }

        bool emitG1 = !compactMode || _lastMotionCode != "G1";
        double clampedFeed = ToolpathLimits.ClampSpeedMmPerMin(feedRate);
        int safePowerS = Math.Max(0, powerS);
        bool emitFeed = alwaysEmitFeed || _currentFeed == null || Math.Abs(_currentFeed.Value - clampedFeed) > 0.5;
        bool emitPower = emitPowerWord && _currentS != safePowerS;

        if (emitFeed) _currentFeed = clampedFeed;
        if (emitPower) _currentS = safePowerS;

        Span<char> lineBuf = stackalloc char[128];
        int pos = 0;
        bool ok = !emitG1 || GCodeWordFormatter.TryAppend(lineBuf, ref pos, "G1 ");
        if (ok)
        {
            ok = GCodeWordFormatter.TryAppend(lineBuf, ref pos, xWord) &&
                 GCodeWordFormatter.TryAppend(lineBuf, ref pos, ' ') &&
                 GCodeWordFormatter.TryAppend(lineBuf, ref pos, yWord);
        }
        if (ok && emitFeed)
        {
            ok = GCodeWordFormatter.TryAppend(lineBuf, ref pos, " F") &&
                 GCodeWordFormatter.TryAppendDouble(lineBuf, ref pos, Math.Round(clampedFeed, 0));
        }
        if (ok && emitPower)
        {
            ok = GCodeWordFormatter.TryAppend(lineBuf, ref pos, " S") &&
                 GCodeWordFormatter.TryAppendInt(lineBuf, ref pos, safePowerS);
        }

        if (ok)
        {
            lines.Add(new string(lineBuf[..pos]));
        }
        else
        {
            var sb = new StringBuilder(xWord.Length + yWord.Length + 32);
            if (emitG1) sb.Append("G1 ");
            sb.Append(xWord).Append(' ').Append(yWord);
            if (emitFeed) sb.Append(" F").Append(Math.Round(clampedFeed, 0).ToString(CultureInfo.InvariantCulture));
            if (emitPower) sb.Append(" S").Append(safePowerS.ToString(CultureInfo.InvariantCulture));
            lines.Add(sb.ToString());
        }

        _lastMotionCode = "G1";
    }
}
