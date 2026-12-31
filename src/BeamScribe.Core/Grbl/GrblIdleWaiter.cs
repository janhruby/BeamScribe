namespace BeamScribe.Core.Grbl;

internal sealed class GrblIdleWaiter(
    Lock streamLock,
    TimeProvider timeProvider,
    Func<bool> isTransportConnected,
    Func<GrblState> getState,
    Func<string?> getLastStreamError,
    Func<bool> isDisposed,
    Action sendStatusPollNow,
    Action<LogDirection, string> log)
{
    private readonly SingleWaiterSignal _statusWaiter = new();
    private long _statusVersion;
    private bool _idleProbeTimedOut;
    private volatile bool _isWaitingForIdle;

    public bool IsWaitingForIdle => _isWaitingForIdle;

    public void OnStatusUpdatedLocked(bool fromTransport)
    {
        if (fromTransport) _statusVersion++;
        _statusWaiter.Signal();
    }

    public void ResetLocked()
    {
        _idleProbeTimedOut = false;
        _statusWaiter.Signal();
    }

    public void SignalLocked() => _statusWaiter.Signal();

    public async Task WaitForIdleAsync(
        TimeSpan probeTimeout,
        CancellationToken ct)
    {
        long lastSeenVersion;
        lock (streamLock)
        {
            lastSeenVersion = _statusVersion;
            _idleProbeTimedOut = false;
            _statusWaiter.Reset();
        }

        _isWaitingForIdle = true;
        bool receivedFreshStatus = false;
        bool probeTimerDisabled = false;
        bool sawBusyState = false;
        int consecutiveIdleCount = 0;

        using ITimer probeTimer = timeProvider.CreateTimer(
            static state => ((GrblIdleWaiter)state!).OnIdleProbeTimeout(),
            this,
            dueTime: probeTimeout,
            period: Timeout.InfiniteTimeSpan);

        try
        {
            sendStatusPollNow();

            while (true)
            {
                ValueTask<bool> waitTask = default;
                bool sendConfirmingPoll = false;
                bool timedOutWithoutStatus = false;
                bool disableProbeTimerNow = false;
                string? terminalError = null;

                lock (streamLock)
                {
                    ct.ThrowIfCancellationRequested();

                    string? streamError = getLastStreamError();
                    if (streamError != null)
                    {
                        terminalError = streamError;
                    }
                    else if (!isTransportConnected())
                    {
                        terminalError = "Serial connection lost while waiting for machine to finish.";
                    }
                    else if (_statusVersion > lastSeenVersion)
                    {
                        lastSeenVersion = _statusVersion;
                        receivedFreshStatus = true;
                        if (!probeTimerDisabled)
                        {
                            probeTimerDisabled = true;
                            disableProbeTimerNow = true;
                        }

                        switch (getState())
                        {
                            case GrblState.Idle:
                            case GrblState.Check:
                                if (sawBusyState || ++consecutiveIdleCount >= 2)
                                {
                                    return;
                                }

                                sendConfirmingPoll = true;
                                break;

                            case GrblState.Alarm:
                                terminalError = "GRBL entered Alarm state before job motion completed.";
                                break;

                            case GrblState.Disconnected:
                                terminalError = "Serial connection lost while waiting for machine to finish.";
                                break;

                            default:
                                sawBusyState = true;
                                consecutiveIdleCount = 0;
                                break;
                        }
                    }
                    else if (!receivedFreshStatus && _idleProbeTimedOut)
                    {
                        timedOutWithoutStatus = true;
                    }

                    if (terminalError == null && !timedOutWithoutStatus)
                    {
                        waitTask = _statusWaiter.WaitAsync();
                    }
                }

                if (disableProbeTimerNow)
                {
                    probeTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                }

                if (terminalError != null) throw new InvalidOperationException(terminalError);

                if (timedOutWithoutStatus)
                {
                    log(LogDirection.System, "No GRBL status response received while waiting for machine idle; continuing.");
                    return;
                }

                if (sendConfirmingPoll) sendStatusPollNow();

                await waitTask.ConfigureAwait(false);
            }
        }
        finally
        {
            _isWaitingForIdle = false;
            lock (streamLock)
            {
                _idleProbeTimedOut = false;
            }
        }
    }

    private void OnIdleProbeTimeout()
    {
        if (isDisposed() || !_isWaitingForIdle) return;
        lock (streamLock)
        {
            _idleProbeTimedOut = true;
            _statusWaiter.Signal();
        }
    }
}
