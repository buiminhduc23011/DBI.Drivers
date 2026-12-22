namespace DBI.Drivers.Core.Transport;

/// <summary>Bounded, cancellable access to a stateful SDK. The SDK operation must honor its token.</summary>
public sealed class SessionGate
{
    readonly object _sync = new();
    readonly SemaphoreSlim _access = new(1);
    readonly SemaphoreSlim _close = new(1);
    readonly int _limit;
    readonly TimeProvider _clock;
    CancellationTokenSource _lifetime = new();
    int _pending;
    bool _closing;
    volatile bool _disposed;

    public SessionGate(int maxPending, TimeProvider clock)
    {
        if (maxPending is < 1 or > 1024) throw new ArgumentOutOfRangeException(nameof(maxPending));
        _limit = maxPending;
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public bool IsDisposed => _disposed;

    /// <summary>The deadline starts at admission and includes waiting for access.</summary>
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (timeout < TimeSpan.FromMilliseconds(1) || timeout > TimeSpan.FromMinutes(10))
            throw new ArgumentOutOfRangeException(nameof(timeout));
        using var timer = new CancellationTokenSource(timeout, _clock);
        CancellationToken lifetime;
        CancellationTokenSource linked;
        lock (_sync)
        {
            if (_disposed) throw new PlcException(new(PlcErrorKind.Disposed, "Session disposed."));
            if (_closing) throw new PlcException(new(PlcErrorKind.Disconnected, "Session is closing."));
            if (_pending >= _limit) throw PlcException.Capacity("Session queue full.");
            lifetime = _lifetime.Token;
            linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime, timer.Token, cancellationToken);
            _pending++;
        }
        try
        {
            await _access.WaitAsync(linked.Token).ConfigureAwait(false);
            try
            {
                linked.Token.ThrowIfCancellationRequested();
                return await operation(linked.Token).ConfigureAwait(false);
            }
            finally { _access.Release(); }
        }
        catch (OperationCanceledException ex)
        {
            bool timeoutHit = timer.IsCancellationRequested && !cancellationToken.IsCancellationRequested && !lifetime.IsCancellationRequested;
            var error = timeoutHit ? new PlcError(PlcErrorKind.Timeout, "Session deadline expired.") :
                new PlcError(PlcErrorKind.Cancelled, "Session operation cancelled.");
            throw new PlcException(error, innerException: ex);
        }
        finally
        {
            linked.Dispose();
            lock (_sync) _pending--;
        }
    }

    /// <summary>Cancel outstanding work and release resources under exclusive access, once per close.
    /// After entry, release must perform its own bounded cleanup even when the caller cancels.</summary>
    public async Task CloseAsync(bool dispose, Func<Task> release, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(release);
        await _close.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_sync)
            {
                if (_disposed) return;
                _closing = true;
            }
            try { await _lifetime.CancelAsync().ConfigureAwait(false); }
            finally
            {
                await _access.WaitAsync().ConfigureAwait(false);
                try { await release().ConfigureAwait(false); }
                finally
                {
                    lock (_sync)
                    {
                        _lifetime.Dispose();
                        if (dispose) _disposed = true;
                        else _lifetime = new();
                        _closing = false;
                    }
                    _access.Release();
                }
            }
        }
        finally { _close.Release(); }
    }
}
