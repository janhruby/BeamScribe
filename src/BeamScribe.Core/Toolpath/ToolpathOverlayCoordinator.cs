using System;
using System.Threading;
using System.Threading.Tasks;
using BeamScribe.Core.Models;

namespace BeamScribe.Core.Toolpath;

public sealed class ToolpathOverlayCoordinator : IDisposable
{
    private readonly Func<LaserDocument, MachineProfile, CancellationToken, ToolpathJob> _generate;
    private readonly Action<Action> _dispatchToUi;
    private readonly Action<ToolpathJob?> _applyOverlay;
    private readonly Action<ToolpathLimitExceededException, bool>? _onLimitExceeded;

    private CancellationTokenSource? _activeCts;
    private long _version;
    private int _disposed;

    public Task? LastBuildTask { get; private set; }

    public ToolpathOverlayCoordinator(
        ToolpathGenerator generator,
        Action<Action> dispatchToUi,
        Action<ToolpathJob?> applyOverlay,
        Action<ToolpathLimitExceededException, bool>? onLimitExceeded = null)
        : this(
            (doc, profile, ct) => generator.Generate(doc, profile, ct),
            dispatchToUi,
            applyOverlay,
            onLimitExceeded)
    {
        ArgumentNullException.ThrowIfNull(generator);
    }

    public ToolpathOverlayCoordinator(
        Func<LaserDocument, MachineProfile, CancellationToken, ToolpathJob> generate,
        Action<Action> dispatchToUi,
        Action<ToolpathJob?> applyOverlay,
        Action<ToolpathLimitExceededException, bool>? onLimitExceeded = null)
    {
        _generate = generate ?? throw new ArgumentNullException(nameof(generate));
        _dispatchToUi = dispatchToUi ?? throw new ArgumentNullException(nameof(dispatchToUi));
        _applyOverlay = applyOverlay ?? throw new ArgumentNullException(nameof(applyOverlay));
        _onLimitExceeded = onLimitExceeded;
    }

    public void Clear()
    {
        Interlocked.Increment(ref _version);
        CancelAndDisposeActiveCts();
        if (Volatile.Read(ref _disposed) == 0)
        {
            _applyOverlay(null);
        }
    }

    public void ScheduleRebuild(
        LaserDocument documentSnapshot,
        MachineProfile profileSnapshot,
        bool reportLimitError = false)
    {
        ArgumentNullException.ThrowIfNull(documentSnapshot);
        ArgumentNullException.ThrowIfNull(profileSnapshot);

        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        long version = Interlocked.Increment(ref _version);
        CancelAndDisposeActiveCts();

        var cts = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _activeCts, cts);
        if (previous != null)
        {
            CancelAndDispose(previous);
        }

        if (Volatile.Read(ref _disposed) != 0)
        {
            CancelAndDisposeActiveCts();
            return;
        }

        var token = cts.Token;
        LastBuildTask = RunRebuildAsync(documentSnapshot, profileSnapshot, version, reportLimitError, token);
    }

    private async Task RunRebuildAsync(
        LaserDocument documentSnapshot,
        MachineProfile profileSnapshot,
        long version,
        bool reportLimitError,
        CancellationToken token)
    {
        try
        {
            var job = await Task.Run(() => _generate(documentSnapshot, profileSnapshot, token), token)
                .ConfigureAwait(false);

            if (IsStaleOrDisposed(version, token))
            {
                return;
            }

            _dispatchToUi(() =>
            {
                if (IsStaleOrDisposed(version, token))
                {
                    return;
                }

                _applyOverlay(job);
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer edit, overlay toggle, or disposal.
        }
        catch (ToolpathLimitExceededException ex)
        {
            if (IsStaleOrDisposed(version, token))
            {
                return;
            }

            _dispatchToUi(() =>
            {
                if (IsStaleOrDisposed(version, token))
                {
                    return;
                }

                _applyOverlay(null);
                _onLimitExceeded?.Invoke(ex, reportLimitError);
            });
        }
    }

    private bool IsStaleOrDisposed(long version, CancellationToken token)
        => Volatile.Read(ref _disposed) != 0
           || token.IsCancellationRequested
           || version != Volatile.Read(ref _version);

    private void CancelAndDisposeActiveCts()
    {
        var cts = Interlocked.Exchange(ref _activeCts, null);
        if (cts != null)
        {
            CancelAndDispose(cts);
        }
    }

    private static void CancelAndDispose(CancellationTokenSource cts)
    {
        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            cts.Dispose();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Interlocked.Increment(ref _version);
        CancelAndDisposeActiveCts();
    }
}
