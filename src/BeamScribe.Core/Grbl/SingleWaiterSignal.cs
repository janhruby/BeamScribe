using System.Threading.Tasks.Sources;

namespace BeamScribe.Core.Grbl;

internal sealed class SingleWaiterSignal : IValueTaskSource<bool>
{
    private ManualResetValueTaskSourceCore<bool> _core;
    private bool _isWaiting;

    public SingleWaiterSignal()
    {
        _core.RunContinuationsAsynchronously = true;
    }

    public void Reset()
    {
        _core.Reset();
        _isWaiting = false;
    }

    public ValueTask<bool> WaitAsync()
    {
        _core.Reset();
        _isWaiting = true;
        return new ValueTask<bool>(this, _core.Version);
    }

    public void Signal()
    {
        if (_isWaiting)
        {
            _isWaiting = false;
            _core.SetResult(true);
        }
    }

    public bool GetResult(short token) => _core.GetResult(token);
    public ValueTaskSourceStatus GetStatus(short token) => _core.GetStatus(token);
    public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags)
        => _core.OnCompleted(continuation, state, token, flags);
}
