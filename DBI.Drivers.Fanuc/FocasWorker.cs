using System.Collections.Concurrent;
using DBI.Drivers.Core;

namespace DBI.Drivers.Fanuc;

// A FOCAS handle may only be used and freed by the thread that acquired it.
// SessionGate handles admission. At most one work item is handed to this thread.
internal sealed class FocasWorker
{
    readonly BlockingCollection<Action> _requests = new(1);
    readonly TaskCompletionSource<PlcError?> _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    IFocasSdk? _sdk;
    ushort? _handle;
    volatile bool _stopping;
    volatile bool _allocated;
    volatile FocasSystemInfo? _identity;

    public Task<PlcError?> Stopped => _stopped.Task;
    public bool Stopping => _stopping;
    public FocasSystemInfo? Identity => _stopping ? null : _identity;
    public PlcConnectionState State => _stopping || !_allocated ? PlcConnectionState.Disconnected :
        _identity == null ? PlcConnectionState.Open : PlcConnectionState.Communicating;

    public FocasWorker() => new Thread(Loop) { IsBackground = true, Name = "FOCAS session" }.Start();

    public void Stop()
    {
        lock (_requests)
        {
            if (_stopping) return;
            _stopping = true;
            _requests.CompleteAdding();
        }
    }

    void Loop()
    {
        try
        {
            foreach (var work in _requests.GetConsumingEnumerable()) work();
        }
        finally
        {
            PlcError? error = null;
            try
            {
                if (_handle is ushort handle)
                {
                    short result = _sdk!.Free(handle);
                    if (result != 0) error = new FocasError("cnc_freelibhndl", result);
                }
            }
            catch (Exception) { error = new(PlcErrorKind.Transport, "FOCAS handle release failed."); }
            try { _sdk?.Dispose(); }
            catch (Exception) { error ??= new(PlcErrorKind.Transport, "FOCAS SDK cleanup failed."); }
            _sdk = null;
            _handle = null;
            _identity = null;
            _allocated = false;
            lock (_requests) _requests.Dispose();
            _stopped.TrySetResult(error);
        }
    }

    public Task<FocasSystemInfo> OpenAsync(Func<IFocasSdk> create, FocasConfiguration config, CancellationToken ct) =>
        ExecuteAsync(() =>
        {
            try { _sdk = create() ?? throw new InvalidOperationException(); }
            catch (PlcException) { throw; }
            catch (Exception) { throw new PlcException(new(PlcErrorKind.Configuration, "FOCAS SDK creation failed.")); }
            ct.ThrowIfCancellationRequested();
            short status = _sdk.Allocate(config.Host, (ushort)config.Port, config.NativeTimeoutSeconds, out var handle);
            if (status != 0) throw new PlcException(new FocasError("cnc_allclibhndl3", status));
            _handle = handle;
            _allocated = true;
            ct.ThrowIfCancellationRequested();
            _identity = FocasRecord.Identify(ReadRecord(FocasFunction.SystemInfo), config);
            return _identity;
        }, ct);

    public Task<byte[]> ReadAsync(FocasFunction function, CancellationToken ct) =>
        ExecuteAsync(() => ReadRecord(function), ct);

    byte[] ReadRecord(FocasFunction function)
    {
        var (name, size) = FocasRecord.Layout(function);
        byte[] record = new byte[size];
        short result = _sdk!.Read(_handle!.Value, function, record);
        if (result != 0) throw new PlcException(new FocasError(name, result));
        return record;
    }

    async Task<T> ExecuteAsync<T>(Func<T> operation, CancellationToken ct)
    {
        var reply = new TaskCompletionSource<(T? Value, PlcError? Error)>(TaskCreationOptions.RunContinuationsAsynchronously);
        ct.ThrowIfCancellationRequested();
        if (_stopping || !_requests.TryAdd(() =>
        {
            // The caller may abandon a synchronous native call. Always finish on this thread,
            // discard the result and drain the handle before the next session starts.
            if (ct.IsCancellationRequested) { reply.TrySetCanceled(ct); return; }
            try { reply.TrySetResult((operation(), null)); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { reply.TrySetCanceled(ct); }
            catch (PlcException ex) { reply.TrySetResult((default, ex.Error)); }
            catch (Exception) { reply.TrySetResult((default, new(PlcErrorKind.Transport, "FOCAS SDK call failed."))); }
        }))
            throw new PlcException(new(PlcErrorKind.Disconnected, "FOCAS worker is stopping."));

        try
        {
            var (value, error) = await reply.Task.WaitAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (error != null) throw new PlcException(error);
            return value!;
        }
        catch (OperationCanceledException)
        {
            Stop();
            throw;
        }
    }
}
