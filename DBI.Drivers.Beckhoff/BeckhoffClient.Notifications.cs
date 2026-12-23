using DBI.Drivers.Core;
using TwinCAT.Ads;

namespace DBI.Drivers.Beckhoff;

public sealed partial class BeckhoffClient
{
    readonly object _events = new();

    public Task<AdsWatch> WatchAsync(PlcTagRequest tag, int cycleMs = 100, int capacity = 32,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tag);
        var symbol = new AdsTag(tag);
        if (cycleMs is < 1 or > 60000) throw new ArgumentOutOfRangeException(nameof(cycleMs));
        if (capacity is < 1 or > 1024 || symbol.Size * capacity > 1024 * 1024)
            throw PlcException.Capacity("Invalid ADS notification buffer size.");
        return RunAsync(false, async (client, ct) =>
        {
            if (_watches.Count >= _options.MaxSubscriptions)
                throw PlcException.Capacity("ADS notification limit reached.");
            var watch = new AdsWatch(this, symbol, cycleMs, capacity);
            _watches.TryAdd(watch, 0);
            try
            {
                await AttachAsync(client, watch, ct).ConfigureAwait(false);
                return watch;
            }
            catch
            {
                _watches.TryRemove(watch, out _);
                watch.Complete();
                throw;
            }
        }, cancellationToken);
    }

    async Task AttachAsync(AdsClient client, AdsWatch watch, CancellationToken ct)
    {
        await HandleAsync(client, watch.Symbol, false, ct).ConfigureAwait(false);
        lock (_events)
        {
            RequireUsable(client);
            watch.Activate();
        }
        // The SDK owns a reference to the handle acquired through the symbol overload.
        var result = await client.AddDeviceNotificationAsync(watch.Symbol.Tag.Address, watch.Symbol.Size,
            new NotificationSettings(AdsTransMode.OnChange, watch.IntervalMs, 0), watch, ct).ConfigureAwait(false);
        Validate(result.ErrorCode, ct);
        watch.Handle = result.Handle;
        RequireUsable(client);
    }

    void OnSample(object? sender, AdsNotificationEventArgs e)
    {
        lock (_events)
        {
            if (_stale || !ReferenceEquals(sender, _client) || e.UserData is not AdsWatch watch ||
                !_watches.ContainsKey(watch)) return;
            watch.Receive(e.Data, e.TimeStamp);
        }
    }

    internal async Task RemoveAsync(AdsWatch watch)
    {
        try
        {
            await _gate.RunAsync(async ct =>
            {
                if (!_watches.TryRemove(watch, out _)) return true;
                watch.Complete();
                if (_client != null && !_stale && watch.Handle is uint id)
                {
                    watch.Handle = null;
                    try
                    {
                        var result = await _client.DeleteDeviceNotificationAsync(id, ct).ConfigureAwait(false);
                        Validate(result.ErrorCode, ct);
                    }
                    catch (Exception e)
                    {
                        await ReleaseAsync(false, ct).ConfigureAwait(false);
                        throw Normalize(e, ct);
                    }
                }
                return true;
            }, _options.TransactionTimeout).ConfigureAwait(false);
        }
        catch (PlcException ex) when (ex.Error.Kind is PlcErrorKind.Disposed or PlcErrorKind.Disconnected or PlcErrorKind.Cancelled)
        {
            _watches.TryRemove(watch, out _);
            watch.Complete();
        }
    }
}
