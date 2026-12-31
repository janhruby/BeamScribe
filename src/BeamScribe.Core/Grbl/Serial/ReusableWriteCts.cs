namespace BeamScribe.Core.Grbl;

internal sealed class ReusableWriteCts
{
    private int _users = 1;
    public CancellationTokenSource Cts { get; } = new();

    public bool TryAddUser()
    {
        int current;
        do
        {
            current = Volatile.Read(ref _users);
            if (current == 0) return false;
        }
        while (Interlocked.CompareExchange(ref _users, current + 1, current) != current);
        return true;
    }

    public void ReleaseUser()
    {
        if (Interlocked.Decrement(ref _users) == 0)
        {
            Cts.Dispose();
        }
    }
}
