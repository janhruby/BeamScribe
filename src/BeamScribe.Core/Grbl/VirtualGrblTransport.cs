using System.Globalization;
using System.Text.RegularExpressions;

namespace BeamScribe.Core.Grbl;

/// <summary>
/// In-memory GRBL 1.1h simulator for testing without hardware.
/// Supports G0/G1/G90/G91/G92/G10/$H/$X/$J=/$$/M3/M4/M5/?/!/~/0x18/0x85.
/// </summary>
public sealed partial class VirtualGrblTransport : IGrblTransport
{
    private const int MaxPlannerBlocks = 12;

    private readonly Lock _stateLock = new();
    private readonly double _speedMultiplier;
    private readonly Queue<(double X, double Y, double Feed, int S)> _motionQueue = new();
    private readonly Queue<string> _pendingCommands = new();

    private CancellationTokenSource? _simCts;
    private Task? _simTask;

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

    // Active segment being interpolated
    private bool _hasSegment;
    private double _segStartX, _segStartY, _segTargetX, _segTargetY, _segLength, _segProgress, _segFeed;

    public bool IsConnected { get; private set; }
    public string PortName { get; private set; } = string.Empty;

    public event Action<string>? LineReceived;
#pragma warning disable CS0067
    public event Action<string>? ErrorOccurred;
#pragma warning restore CS0067

    public VirtualGrblTransport(double speedMultiplier = 1.0)
    {
        _speedMultiplier = Math.Max(0.1, speedMultiplier);
    }

    public Task ConnectAsync(string port, int baudRate, GrblConnectionOptions? options, CancellationToken ct = default)
        => ConnectAsync(port, baudRate, ct);

    public Task ConnectAsync(string port, int baudRate, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        IsConnected = true;
        PortName = port;
        _state = GrblState.Idle;
        _modalIsRapid = false;
        _mistCoolantActive = false;
        _floodCoolantActive = false;
        _simCts = new CancellationTokenSource();
        _simTask = Task.Run(() => SimulationLoopAsync(_simCts.Token), _simCts.Token);
        LineReceived?.Invoke("Grbl 1.1h ['$' for help] (Virtual Simulator)");
        return Task.CompletedTask;
    }

    public async Task DisconnectAsync()
    {
        IsConnected = false;
        lock (_stateLock)
        {
            _pendingCommands.Clear();
            _motionQueue.Clear();
            _mistCoolantActive = false;
            _floodCoolantActive = false;
        }

        var simCts = Interlocked.Exchange(ref _simCts, null);
        if (simCts != null)
        {
            try
            {
                await simCts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
            }
        }

        var simTask = Interlocked.Exchange(ref _simTask, null);
        if (simTask != null)
        {
            try { await simTask.ConfigureAwait(false); } catch { }
        }

        simCts?.Dispose();
        PortName = string.Empty;
    }

    public Task SendLineAsync(string line, CancellationToken ct = default)
    {
        if (!IsConnected) throw new InvalidOperationException("Simulator not connected.");
        string trimmed = GrblController.StripComments(line);
        if (string.IsNullOrEmpty(trimmed))
        {
            LineReceived?.Invoke("ok");
            return Task.CompletedTask;
        }

        lock (_stateLock)
        {
            _pendingCommands.Enqueue(trimmed);
        }
        DrainPendingCommands();
        return Task.CompletedTask;
    }

    public void SendRealtimeByte(byte value)
    {
        if (!IsConnected) return;

        switch (value)
        {
            case (byte)'?':
                EmitStatusReport();
                break;

            case (byte)'!':
                lock (_stateLock)
                {
                    if (_state is GrblState.Run or GrblState.Jog)
                    {
                        _holdRequested = true;
                        _state = GrblState.Hold;
                        _activeS = 0;
                    }
                }
                break;

            case (byte)'~':
                lock (_stateLock)
                {
                    if (_state == GrblState.Hold)
                    {
                        _holdRequested = false;
                        _state = (_hasSegment || _motionQueue.Count > 0) ? GrblState.Run : GrblState.Idle;
                    }
                }
                DrainPendingCommands();
                break;

            case 0x18: // Soft reset
                lock (_stateLock)
                {
                    _pendingCommands.Clear();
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
                LineReceived?.Invoke("Grbl 1.1h ['$' for help] (Reset)");
                break;

            case 0x85: // Jog cancel
                lock (_stateLock)
                {
                    if (_jogActive)
                    {
                        _motionQueue.Clear();
                        _hasSegment = false;
                        _jogActive = false;
                        _activeFeed = 0;
                        _state = GrblState.Idle;
                    }
                }
                break;

            case 0xA0: // Toggle flood coolant (M8)
                lock (_stateLock)
                {
                    _floodCoolantActive = !_floodCoolantActive;
                }
                break;

            case 0xA1: // Toggle mist coolant (M7)
                lock (_stateLock)
                {
                    _mistCoolantActive = !_mistCoolantActive;
                }
                break;
        }
    }

    private void DrainPendingCommands()
    {
        while (IsConnected)
        {
            string nextCmd;
            lock (_stateLock)
            {
                if (_pendingCommands.Count == 0 || _holdRequested || _motionQueue.Count >= MaxPlannerBlocks)
                {
                    break;
                }
                nextCmd = _pendingCommands.Dequeue();
            }
            ProcessCommand(nextCmd);
        }
    }

    private void ProcessCommand(string cmd)
    {
        if (cmd.Equals("$$", StringComparison.Ordinal))
        {
            LineReceived?.Invoke("$0=10");
            LineReceived?.Invoke("$30=1000");
            LineReceived?.Invoke("$31=0");
            LineReceived?.Invoke("$32=1");
            LineReceived?.Invoke("$110=6000.000");
            LineReceived?.Invoke("$111=6000.000");
            LineReceived?.Invoke("$130=400.000");
            LineReceived?.Invoke("$131=400.000");
            LineReceived?.Invoke("ok");
            return;
        }

        if (cmd.Equals("$H", StringComparison.OrdinalIgnoreCase))
        {
            lock (_stateLock)
            {
                _motionQueue.Clear();
                _hasSegment = false;
                _mposX = 0;
                _mposY = 0;
                _state = GrblState.Idle;
            }
            LineReceived?.Invoke("ok");
            return;
        }

        if (cmd.StartsWith("$J=", StringComparison.OrdinalIgnoreCase))
        {
            EnqueueJog(cmd[3..]);
            LineReceived?.Invoke("ok");
            return;
        }

        if (cmd.StartsWith('$'))
        {
            // Accept $32=1 etc.
            LineReceived?.Invoke("ok");
            return;
        }

        if (cmd.StartsWith("G10", StringComparison.OrdinalIgnoreCase) ||
            cmd.StartsWith("G92", StringComparison.OrdinalIgnoreCase))
        {
            lock (_stateLock)
            {
                double x = TryGetWord(cmd, 'X', out double wx) ? wx : _mposX - _wcoX;
                double y = TryGetWord(cmd, 'Y', out double wy) ? wy : _mposY - _wcoY;
                _wcoX = _mposX - x;
                _wcoY = _mposY - y;
            }
            LineReceived?.Invoke("ok");
            return;
        }

        lock (_stateLock)
        {
            if (G90Regex().IsMatch(cmd)) _isAbsolute = true;
            if (G91Regex().IsMatch(cmd)) _isAbsolute = false;
            if (M3Regex().IsMatch(cmd)) _laserMode = 3;
            if (M4Regex().IsMatch(cmd)) _laserMode = 4;
            if (M5Regex().IsMatch(cmd)) { _laserMode = 0; _modalS = 0; }
            if (M7Regex().IsMatch(cmd)) _mistCoolantActive = true;
            if (M8Regex().IsMatch(cmd)) _floodCoolantActive = true;
            if (M9Regex().IsMatch(cmd)) { _mistCoolantActive = false; _floodCoolantActive = false; }
            if (G0Regex().IsMatch(cmd)) _modalIsRapid = true;
            if (G1Regex().IsMatch(cmd)) _modalIsRapid = false;

            if (TryGetWord(cmd, 'F', out double f)) _modalFeed = Math.Max(1.0, f);
            if (TryGetWord(cmd, 'S', out double s)) _modalS = Math.Max(0, (int)Math.Round(s));

            bool isRapid = _modalIsRapid;
            bool hasX = TryGetWord(cmd, 'X', out double rx);
            bool hasY = TryGetWord(cmd, 'Y', out double ry);

            if (hasX || hasY)
            {
                var (lastX, lastY) = GetPlannedTailMachinePos();
                double targetX = _isAbsolute
                    ? (hasX ? rx + _wcoX : lastX)
                    : (lastX + (hasX ? rx : 0));
                double targetY = _isAbsolute
                    ? (hasY ? ry + _wcoY : lastY)
                    : (lastY + (hasY ? ry : 0));

                int effectiveS = (!isRapid && _laserMode > 0) ? _modalS : 0;
                double feed = isRapid ? 4000.0 : _modalFeed;
                _motionQueue.Enqueue((targetX, targetY, feed, effectiveS));
                if (!_holdRequested) _state = GrblState.Run;
            }
        }

        LineReceived?.Invoke("ok");
    }

    private void EnqueueJog(string body)
    {
        lock (_stateLock)
        {
            bool abs = JogG90Regex().IsMatch(body);
            bool rel = JogG91Regex().IsMatch(body);
            bool useAbs = abs || (!rel && _isAbsolute);
            double feed = TryGetWord(body, 'F', out double f) ? Math.Max(10, f) : 2000;
            bool hasX = TryGetWord(body, 'X', out double rx);
            bool hasY = TryGetWord(body, 'Y', out double ry);

            var (lastX, lastY) = GetPlannedTailMachinePos();
            double tx = useAbs ? (hasX ? rx + _wcoX : lastX) : lastX + (hasX ? rx : 0);
            double ty = useAbs ? (hasY ? ry + _wcoY : lastY) : lastY + (hasY ? ry : 0);

            _motionQueue.Enqueue((tx, ty, feed, 0));
            _jogActive = true;
            if (!_holdRequested) _state = GrblState.Jog;
        }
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

    private async Task SimulationLoopAsync(CancellationToken ct)
    {
        const int tickMs = 20;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(tickMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            lock (_stateLock)
            {
                if (_holdRequested) continue;

                double dtSec = (tickMs / 1000.0) * _speedMultiplier;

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

            DrainPendingCommands();
        }
    }

    private void EmitStatusReport()
    {
        string msg;
        lock (_stateLock)
        {
            string accessories = string.Concat(
                _laserMode > 0 ? "S" : string.Empty,
                _floodCoolantActive ? "F" : string.Empty,
                _mistCoolantActive ? "M" : string.Empty);
            string accessoryField = accessories.Length > 0 ? $"|A:{accessories}" : string.Empty;

            msg = string.Format(
                CultureInfo.InvariantCulture,
                "<{0}|MPos:{1:0.000},{2:0.000},0.000|FS:{3:0},{4}|WCO:{5:0.000},{6:0.000},0.000|Ov:100,100,100{7}>",
                _state, _mposX, _mposY, _activeFeed, _activeS, _wcoX, _wcoY, accessoryField);
        }
        LineReceived?.Invoke(msg);
    }

    private static bool TryGetWord(string cmd, char letter, out double value)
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

    public void Dispose()
    {
        _simCts?.Cancel();
        _simCts?.Dispose();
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
