using System.Globalization;

namespace BeamScribe.Core.Grbl;

internal sealed class VirtualGrblMotionEngine
{
    public const int MaxPlannerBlocks = 12;

    private readonly Queue<(double X, double Y, double Feed, int S)> _motionQueue = new();

    private GrblState _state = GrblState.Idle;
    private double _mposX, _mposY;
    private double _wcoX, _wcoY;
    private bool _isAbsolute = true;
    private bool _modalIsRapid;
    private double _modalFeed = 1000;
    private int _modalS;
    private int _laserMode; // 0=off, 3=M3, 4=M4
    private bool _mistCoolantActive;
    private bool _floodCoolantActive;
    private double _activeFeed;
    private int _activeS;
    private bool _holdRequested;
    private bool _jogActive;

    private bool _hasSegment;
    private double _segStartX, _segStartY, _segTargetX, _segTargetY, _segLength, _segProgress, _segFeed;

    public bool CanDequeueCommand => !_holdRequested && _motionQueue.Count < MaxPlannerBlocks;

    public void ResetOnConnect()
    {
        _state = GrblState.Idle;
        _modalIsRapid = false;
        _mistCoolantActive = false;
        _floodCoolantActive = false;
    }

    public void ClearOnDisconnect()
    {
        _motionQueue.Clear();
        _mistCoolantActive = false;
        _floodCoolantActive = false;
    }

    public void RequestHold()
    {
        if (_state is GrblState.Run or GrblState.Jog)
        {
            _holdRequested = true;
            _state = GrblState.Hold;
            _activeS = 0;
        }
    }

    public bool ResumeFromHold()
    {
        if (_state != GrblState.Hold) return false;
        _holdRequested = false;
        _state = (_hasSegment || _motionQueue.Count > 0) ? GrblState.Run : GrblState.Idle;
        return true;
    }

    public void SoftReset()
    {
        _motionQueue.Clear();
        _hasSegment = false;
        _holdRequested = false;
        _jogActive = false;
        _laserMode = 0;
        _mistCoolantActive = false;
        _floodCoolantActive = false;
        _modalS = 0;
        _activeS = 0;
        _activeFeed = 0;
        _isAbsolute = true;
        _modalIsRapid = false;
        _state = GrblState.Idle;
    }

    public void CancelJog()
    {
        if (!_jogActive) return;
        _motionQueue.Clear();
        _hasSegment = false;
        _jogActive = false;
        _activeFeed = 0;
        _state = GrblState.Idle;
    }

    public void ToggleFloodCoolant() => _floodCoolantActive = !_floodCoolantActive;
    public void ToggleMistCoolant() => _mistCoolantActive = !_mistCoolantActive;

    public void Home()
    {
        _motionQueue.Clear();
        _hasSegment = false;
        _mposX = 0;
        _mposY = 0;
        _state = GrblState.Idle;
    }

    public void ApplyWorkOffset(string cmd)
    {
        double x = VirtualGrblCommandParser.TryGetWord(cmd, 'X', out double wx) ? wx : _mposX - _wcoX;
        double y = VirtualGrblCommandParser.TryGetWord(cmd, 'Y', out double wy) ? wy : _mposY - _wcoY;
        _wcoX = _mposX - x;
        _wcoY = _mposY - y;
    }

    public void EnqueueJog(string body)
    {
        bool abs = VirtualGrblCommandParser.HasJogG90(body);
        bool rel = VirtualGrblCommandParser.HasJogG91(body);
        bool useAbs = abs || (!rel && _isAbsolute);
        double feed = VirtualGrblCommandParser.TryGetWord(body, 'F', out double f) ? Math.Max(10, f) : 2000;
        bool hasX = VirtualGrblCommandParser.TryGetWord(body, 'X', out double rx);
        bool hasY = VirtualGrblCommandParser.TryGetWord(body, 'Y', out double ry);

        var (lastX, lastY) = GetPlannedTailMachinePos();
        double tx = useAbs ? (hasX ? rx + _wcoX : lastX) : lastX + (hasX ? rx : 0);
        double ty = useAbs ? (hasY ? ry + _wcoY : lastY) : lastY + (hasY ? ry : 0);

        _motionQueue.Enqueue((tx, ty, feed, 0));
        _jogActive = true;
        if (!_holdRequested) _state = GrblState.Jog;
    }

    public void ApplyModalAndMotionCommand(string cmd)
    {
        if (VirtualGrblCommandParser.HasG90(cmd)) _isAbsolute = true;
        if (VirtualGrblCommandParser.HasG91(cmd)) _isAbsolute = false;
        if (VirtualGrblCommandParser.HasM3(cmd)) _laserMode = 3;
        if (VirtualGrblCommandParser.HasM4(cmd)) _laserMode = 4;
        if (VirtualGrblCommandParser.HasM5(cmd)) { _laserMode = 0; _modalS = 0; }
        if (VirtualGrblCommandParser.HasM7(cmd)) _mistCoolantActive = true;
        if (VirtualGrblCommandParser.HasM8(cmd)) _floodCoolantActive = true;
        if (VirtualGrblCommandParser.HasM9(cmd)) { _mistCoolantActive = false; _floodCoolantActive = false; }
        if (VirtualGrblCommandParser.HasG0(cmd)) _modalIsRapid = true;
        if (VirtualGrblCommandParser.HasG1(cmd)) _modalIsRapid = false;

        if (VirtualGrblCommandParser.TryGetWord(cmd, 'F', out double f)) _modalFeed = Math.Max(1.0, f);
        if (VirtualGrblCommandParser.TryGetWord(cmd, 'S', out double s)) _modalS = Math.Max(0, (int)Math.Round(s));

        bool hasX = VirtualGrblCommandParser.TryGetWord(cmd, 'X', out double rx);
        bool hasY = VirtualGrblCommandParser.TryGetWord(cmd, 'Y', out double ry);
        if (!hasX && !hasY) return;

        var (lastX, lastY) = GetPlannedTailMachinePos();
        double targetX = _isAbsolute ? (hasX ? rx + _wcoX : lastX) : (lastX + (hasX ? rx : 0));
        double targetY = _isAbsolute ? (hasY ? ry + _wcoY : lastY) : (lastY + (hasY ? ry : 0));

        int effectiveS = (!_modalIsRapid && _laserMode > 0) ? _modalS : 0;
        double feed = _modalIsRapid ? 4000.0 : _modalFeed;
        _motionQueue.Enqueue((targetX, targetY, feed, effectiveS));
        if (!_holdRequested) _state = GrblState.Run;
    }

    public void Step(double dtSec)
    {
        if (_holdRequested) return;

        if (!_hasSegment && _motionQueue.Count > 0)
        {
            var next = _motionQueue.Dequeue();
            _segStartX = _mposX;
            _segStartY = _mposY;
            _segTargetX = next.X;
            _segTargetY = next.Y;
            _segFeed = next.Feed;
            _activeFeed = next.Feed;
            _activeS = next.S;
            double dx = _segTargetX - _segStartX;
            double dy = _segTargetY - _segStartY;
            _segLength = Math.Sqrt(dx * dx + dy * dy);
            _segProgress = 0;
            _hasSegment = true;
        }

        if (_hasSegment)
        {
            double stepMm = (_segFeed / 60.0) * dtSec;
            _segProgress += stepMm;
            if (_segLength < 1e-5 || _segProgress >= _segLength)
            {
                _mposX = _segTargetX;
                _mposY = _segTargetY;
                _hasSegment = false;
                if (_motionQueue.Count == 0)
                {
                    _state = GrblState.Idle;
                    _jogActive = false;
                    _activeFeed = 0;
                    _activeS = _laserMode == 3 ? _modalS : 0;
                }
            }
            else
            {
                double t = _segProgress / _segLength;
                _mposX = _segStartX + (_segTargetX - _segStartX) * t;
                _mposY = _segStartY + (_segTargetY - _segStartY) * t;
            }
        }
        else
        {
            _activeS = _laserMode == 3 ? _modalS : 0;
        }
    }

    public string FormatStatusReport()
    {
        string accessories = string.Concat(
            _laserMode > 0 ? "S" : string.Empty,
            _floodCoolantActive ? "F" : string.Empty,
            _mistCoolantActive ? "M" : string.Empty);
        string accessoryField = accessories.Length > 0 ? $"|A:{accessories}" : string.Empty;

        return string.Format(
            CultureInfo.InvariantCulture,
            "<{0}|MPos:{1:0.000},{2:0.000},0.000|FS:{3:0},{4}|WCO:{5:0.000},{6:0.000},0.000|Ov:100,100,100{7}>",
            _state, _mposX, _mposY, _activeFeed, _activeS, _wcoX, _wcoY, accessoryField);
    }

    private (double X, double Y) GetPlannedTailMachinePos()
    {
        if (_motionQueue.Count > 0)
        {
            (double X, double Y, double, int) last = default;
            foreach (var item in _motionQueue) last = item;
            return (last.X, last.Y);
        }
        return _hasSegment ? (_segTargetX, _segTargetY) : (_mposX, _mposY);
    }
}
