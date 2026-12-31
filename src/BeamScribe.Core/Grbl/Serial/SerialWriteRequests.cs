namespace BeamScribe.Core.Grbl;

internal interface ICancellableWriteRequest
{
    Action<ICancellableWriteRequest, CancellationToken> OnCanceled { get; }
    CancellationToken CallerToken { get; }
    bool TrySetCanceled(CancellationToken cancellationToken);
}

internal struct CallerCancellationRegistration
{
    private CancellationTokenRegistration _registration;

    public void Register(ICancellableWriteRequest request)
    {
        if (request.CallerToken.CanBeCanceled)
        {
            _registration = request.CallerToken.UnsafeRegister(
                static (state, token) =>
                {
                    var req = (ICancellableWriteRequest)state!;
                    req.OnCanceled(req, token);
                },
                request);
        }
    }

    public void Dispose() => _registration.Dispose();
}

internal sealed class LineWriteRequest : TaskCompletionSource, ICancellableWriteRequest
{
    private CallerCancellationRegistration _callerCancel;

    public LineWriteRequest(
        Action<ICancellableWriteRequest, CancellationToken> onCanceled,
        string sanitizedLine,
        CancellationToken callerToken)
        : base(TaskCreationOptions.RunContinuationsAsynchronously)
    {
        OnCanceled = onCanceled;
        SanitizedLine = sanitizedLine;
        CallerToken = callerToken;
    }

    public Action<ICancellableWriteRequest, CancellationToken> OnCanceled { get; }
    public string SanitizedLine { get; }
    public CancellationToken CallerToken { get; }
    public long Generation { get; set; }

    public void RegisterCallerCancellation() => _callerCancel.Register(this);
    public void DisposeRegistration() => _callerCancel.Dispose();
}

internal sealed class EmergencyStopRequest : ICancellableWriteRequest
{
    private readonly TaskCompletionSource? _tcs;
    private CallerCancellationRegistration _callerCancel;

    public EmergencyStopRequest(
        Action<ICancellableWriteRequest, CancellationToken> onCanceled,
        bool trackCompletion,
        CancellationToken callerToken)
    {
        OnCanceled = onCanceled;
        CallerToken = callerToken;
        if (trackCompletion)
        {
            _tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    public Action<ICancellableWriteRequest, CancellationToken> OnCanceled { get; }
    public CancellationToken CallerToken { get; }
    public Task? Task => _tcs?.Task;

    public void RegisterCallerCancellation() => _callerCancel.Register(this);
    public void DisposeRegistration() => _callerCancel.Dispose();
    public void TrySetResult() => _tcs?.TrySetResult();
    public bool TrySetCanceled(CancellationToken cancellationToken) => _tcs?.TrySetCanceled(cancellationToken) ?? false;
}
