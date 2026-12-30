namespace BeamScribe.Core.Grbl;

/// <summary>
/// In-memory GRBL 1.1h simulator for testing without hardware.
/// Supports G0/G1/G90/G91/G92/G10/$H/$X/$J=/$$/M3/M4/M5/?/!/~/0x18/0x85.
/// </summary>
public sealed class VirtualGrblTransport(double speedMultiplier = 1.0) : IGrblTransport
{
    private readonly Lock _stateLock = new();
    private readonly double _speedMultiplier = Math.Max(0.1, speedMultiplier);
    private readonly Queue<string> _pendingCommands = new();
    private readonly VirtualGrblMotionEngine _motion = new();

    private CancellationTokenSource? _simCts;
    private Task? _simTask;

    public bool IsConnected { get; private set; }
    public string PortName { get; private set; } = string.Empty;

    public event Action<string>? LineReceived;
#pragma warning disable CS0067
    public event Action<string>? ErrorOccurred;
#pragma warning restore CS0067

    public Task ConnectAsync(string port, int baudRate, GrblConnectionOptions? options, CancellationToken ct = default)
        => ConnectAsync(port, baudRate, ct);

    public Task ConnectAsync(string port, int baudRate, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        IsConnected = true;
        PortName = port;
        lock (_stateLock)
        {
            _motion.ResetOnConnect();
        }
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
            _motion.ClearOnDisconnect();
        }

        var simCts = Interlocked.Exchange(ref _simCts, null);
        if (simCts != null)
        {
            try { await simCts.CancelAsync().ConfigureAwait(false); }
            catch (ObjectDisposedException) { }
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
                lock (_stateLock) _motion.RequestHold();
                break;

            case (byte)'~':
                lock (_stateLock) _motion.ResumeFromHold();
                DrainPendingCommands();
                break;

            case 0x18: // Soft reset
                lock (_stateLock)
                {
                    _pendingCommands.Clear();
                    _motion.SoftReset();
                }
                LineReceived?.Invoke("Grbl 1.1h ['$' for help] (Reset)");
                break;

            case 0x85: // Jog cancel
                lock (_stateLock) _motion.CancelJog();
                break;

            case 0xA0: // Toggle flood coolant (M8)
                lock (_stateLock) _motion.ToggleFloodCoolant();
                break;

            case 0xA1: // Toggle mist coolant (M7)
                lock (_stateLock) _motion.ToggleMistCoolant();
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
                if (_pendingCommands.Count == 0 || !_motion.CanDequeueCommand) break;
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
            lock (_stateLock) _motion.Home();
            LineReceived?.Invoke("ok");
            return;
        }

        if (cmd.StartsWith("$J=", StringComparison.OrdinalIgnoreCase))
        {
            lock (_stateLock) _motion.EnqueueJog(cmd[3..]);
            LineReceived?.Invoke("ok");
            return;
        }

        if (cmd.StartsWith('$'))
        {
            LineReceived?.Invoke("ok");
            return;
        }

        if (cmd.StartsWith("G10", StringComparison.OrdinalIgnoreCase) ||
            cmd.StartsWith("G92", StringComparison.OrdinalIgnoreCase))
        {
            lock (_stateLock) _motion.ApplyWorkOffset(cmd);
            LineReceived?.Invoke("ok");
            return;
        }

        lock (_stateLock) _motion.ApplyModalAndMotionCommand(cmd);
        LineReceived?.Invoke("ok");
    }

    private async Task SimulationLoopAsync(CancellationToken ct)
    {
        const int tickMs = 20;
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(tickMs, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }

            lock (_stateLock) _motion.Step((tickMs / 1000.0) * _speedMultiplier);
            DrainPendingCommands();
        }
    }

    private void EmitStatusReport()
    {
        string msg;
        lock (_stateLock) msg = _motion.FormatStatusReport();
        LineReceived?.Invoke(msg);
    }

    public void Dispose()
    {
        _simCts?.Cancel();
        _simCts?.Dispose();
    }
}
