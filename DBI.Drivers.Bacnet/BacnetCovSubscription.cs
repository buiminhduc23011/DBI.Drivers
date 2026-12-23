using System.Net.Sockets;
using System.Threading.Channels;
using DBI.Drivers.Core;

namespace DBI.Drivers.Bacnet;

/// <summary>One unconfirmed COV lease. Re-subscribe explicitly if the channel completes with LastError set.</summary>
public sealed class BacnetCovSubscription : IAsyncDisposable
{
    readonly BacnetIpOptions _options;
    readonly BacnetObjectId _target;
    readonly uint _lifetime;
    readonly Channel<BacnetCovNotification> _changes;
    readonly Action<BacnetCovSubscription> _closed;
    readonly TimeProvider _clock;
    readonly TimeSpan _renewAfter;
    readonly CancellationTokenSource _stop = new();
    readonly object _sync = new();
    Stream? _stream;
    Task? _pump, _disposing;
    byte _invoke;
    int _lost;
    volatile PlcError? _error;
    volatile bool _cancelled;
    int _renewals;
    long _lastRequest;

    internal BacnetCovSubscription(uint processId, BacnetIpOptions options, BacnetObjectId target,
        uint lifetimeSeconds, int capacity, TimeProvider clock, Action<BacnetCovSubscription> closed)
    {
        _options = options;
        _target = target;
        _lifetime = lifetimeSeconds;
        _closed = closed;
        _clock = clock;
        _renewAfter = TimeSpan.FromSeconds(lifetimeSeconds / 2d);
        _invoke = options.InitialInvokeId;
        ProcessId = processId;
        _changes = Channel.CreateBounded<BacnetCovNotification>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            AllowSynchronousContinuations = false
        }, _ => Interlocked.Increment(ref _lost));
    }

    public uint ProcessId { get; }
    public int Dropped => Volatile.Read(ref _lost);
    public int Renewals => Volatile.Read(ref _renewals);
    public PlcError? LastError => _error;
    public bool CancellationConfirmed => _cancelled;
    public ChannelReader<BacnetCovNotification> Changes => _changes.Reader;

    internal async Task StartAsync(Func<CancellationToken, ValueTask<Stream>> open, CancellationToken ct)
    {
        try
        {
            _stream = await open(ct).ConfigureAwait(false);
            await RequestAsync(_lifetime, ct).ConfigureAwait(false);
            _pump = RunAsync();
        }
        catch (Exception ex)
        {
            // The server may have accepted the subscription even when the acknowledgement is missing.
            if (_stream != null && ex is not PlcException { Error: BacnetError { Failure: not BacnetFailure.Abort } })
                await CancelLeaseAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            throw new PlcException(Failure(ex), innerException: ex);
        }
    }

    static PlcError Failure(Exception ex) => ex switch
    {
        PlcException p => p.Error,
        OperationCanceledException or TimeoutException => new(PlcErrorKind.Timeout, "BACnet COV deadline expired."),
        SocketException socket => new(PlcErrorKind.Transport, "BACnet COV socket error.", (uint)socket.SocketErrorCode),
        _ => new(PlcErrorKind.Transport, "BACnet COV channel failed.")
    };

    async Task RequestAsync(uint? lifetime, CancellationToken ct)
    {
        byte id = _invoke++;
        var frame = BacnetWriter.Subscription(id, ProcessId, _target, lifetime);
        if (lifetime != null) _lastRequest = _clock.GetTimestamp();
        await _stream!.WriteAsync(frame, ct).ConfigureAwait(false);
        var buffer = new byte[BacnetWriter.MaxApdu + 7];
        for (int attempt = 0; attempt < 32; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            int length = await _stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            var reply = new BacnetReader(buffer.AsMemory(0, length));
            if (reply.IsCov)
            {
                if (lifetime != null) Publish(reply);
                continue;
            }
            if (!reply.Match(id, BacnetWriter.Subscribe)) continue;
            reply.End();
            return;
        }
        throw PlcException.Frame("Too many unrelated BACnet COV datagrams.");
    }

    void Publish(BacnetReader reader)
    {
        var change = reader.Notification(ProcessId, _options.DeviceInstance, _target, _clock.GetUtcNow());
        if (change != null) _changes.Writer.TryWrite(change);
    }

    async Task RunAsync()
    {
        var buffer = new byte[BacnetWriter.MaxApdu + 7];
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var remaining = _renewAfter - _clock.GetElapsedTime(_lastRequest);
                if (remaining <= TimeSpan.Zero)
                    throw new PlcException(new(PlcErrorKind.Timeout, "BACnet COV acknowledgement took too long to renew safely."));
                using (var renew = new CancellationTokenSource(remaining, _clock))
                using (var wait = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, renew.Token))
                {
                    try
                    {
                        while (!wait.IsCancellationRequested)
                        {
                            int count = await _stream!.ReadAsync(buffer, wait.Token).ConfigureAwait(false);
                            var message = new BacnetReader(buffer.AsMemory(0, count));
                            if (message.IsCov) Publish(message);
                        }
                    }
                    catch (OperationCanceledException) when (renew.IsCancellationRequested) { }
                }
                _stop.Token.ThrowIfCancellationRequested();
                var timeout = _options.Connection.TransactionTimeout;
                using var timer = new CancellationTokenSource(timeout < _renewAfter ? timeout : _renewAfter, _clock);
                using var transaction = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, timer.Token);
                await RequestAsync(_lifetime, transaction.Token).ConfigureAwait(false);
                Interlocked.Increment(ref _renewals);
            }
        }
        catch (Exception) when (_stop.IsCancellationRequested) { }
        catch (Exception e) { _error = Failure(e); }
        finally
        {
            await CancelLeaseAsync().ConfigureAwait(false);
            Finish();
        }
    }

    // Cancellation uses the original UDP endpoint and process identifier.
    async Task CancelLeaseAsync()
    {
        using var timeout = new CancellationTokenSource(_options.Connection.TransactionTimeout, _clock);
        try
        {
            await RequestAsync(null, timeout.Token).ConfigureAwait(false);
            _cancelled = true;
        }
        catch (Exception e) { _error ??= Failure(e); }
    }

    void Finish()
    {
        try { _stream?.Dispose(); }
        catch (IOException e) { _error ??= Failure(e); }
        finally
        {
            _changes.Writer.TryComplete();
            _closed(this);
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (_sync) return new(_disposing ??= StopAsync());
    }

    async Task StopAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_pump != null) await _pump.ConfigureAwait(false);
        else Finish();
        _stop.Dispose();
    }
}
