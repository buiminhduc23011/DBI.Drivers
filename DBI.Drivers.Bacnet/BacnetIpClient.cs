using System.Threading.Channels;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;

namespace DBI.Drivers.Bacnet;

/// <summary>Direct BACnet/IP unicast. Confirmed services are serialized. Each COV lease owns its UDP port.</summary>
public sealed class BacnetIpClient : IAsyncDisposable, IPlcTrafficSource
{
    readonly BacnetIpOptions _options;
    readonly WireSession _session;
    readonly SessionGate _subscriptions;
    readonly HashSet<BacnetCovSubscription> _active = [];
    readonly Func<CancellationToken, ValueTask<Stream>> _openCov;
    byte _invoke;
    uint _nextProcess;
    volatile bool _covConfirmed;
    DateTimeOffset Now => _session.Clock.GetUtcNow();

    public BacnetIpClient(BacnetIpOptions options, PlcSessionServices? services = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _options = options;
        _invoke = options.InitialInvokeId;
        services ??= new();
        _openCov = services.OpenStream ?? (ct => DatagramStream.OpenAsync(options.Connection, false, ct));
        _session = new(options.Connection, services with
        {
            OpenStream = services.OpenStream ?? (ct => DatagramStream.OpenAsync(options.Connection, true, ct))
        });
        _subscriptions = new(options.Connection.MaxPending, _session.Clock);
    }

    public PlcConnectionState State => _session.State is PlcConnectionState.Open && _covConfirmed
        ? PlcConnectionState.Communicating : _session.State;
    public ChannelReader<PlcTraffic>? Traffic => _session.Traffic;
    public DriverCapabilities Capabilities => DriverCapabilities.Read | DriverCapabilities.Write |
        DriverCapabilities.BatchRead | DriverCapabilities.Subscription | DriverCapabilities.Traffic;

    public Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (_session.State == PlcConnectionState.Disconnected) _covConfirmed = false;
        return _session.ConnectAsync(cancellationToken);
    }
    public Task DisconnectAsync(CancellationToken cancellationToken = default) => CloseAsync(false, cancellationToken);
    public ValueTask DisposeAsync() => new(CloseAsync(true, default));

    Task CloseAsync(bool dispose, CancellationToken ct) => _subscriptions.CloseAsync(dispose, async () =>
    {
        var operation = dispose ? _session.DisposeAsync().AsTask() : _session.DisconnectAsync();
        BacnetCovSubscription[] watches;
        lock (_active) watches = _active.ToArray();
        await Task.WhenAll(watches.Select(w => w.DisposeAsync().AsTask()).Append(operation)).ConfigureAwait(false);
        _covConfirmed = false;
    }, ct);

    public async Task<PlcReadResult<BacnetValue>> ReadAsync(BacnetTag tag, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tag);
        try
        {
            tag.Validate();
            var result = await ReadOneAsync(tag.Property, cancellationToken).ConfigureAwait(false);
            return Result(tag, result, Now);
        }
        catch (Exception ex) when (IsKnown(ex)) { return Result(tag, new(null, Error(ex)), Now); }
    }

    public async Task<PlcReadResult<T>> ReadAsync<T>(BacnetTag tag, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tag);
        var type = typeof(T);
        if (type != typeof(bool) && type != typeof(int) && type != typeof(uint) && type != typeof(float) &&
            type != typeof(double) && type != typeof(string) && type != typeof(byte[]) && type != typeof(BacnetBits) &&
            type != typeof(BacnetObjectId) && type != typeof(object))
            return new(tag.Id, default, PlcQuality.Bad,
                new(PlcErrorKind.Unsupported, "Unsupported BACnet CLR result type."), Now);
        var read = await ReadAsync(tag, cancellationToken).ConfigureAwait(false);
        if (!read.IsGood) return new(read.Id, default, read.Quality, read.Error, read.TimestampUtc);
        if (read.Value!.Data is T value) return new(read.Id, value, PlcQuality.Good, null, read.TimestampUtc);
        return new(read.Id, default, PlcQuality.Bad,
            new(PlcErrorKind.Conversion, $"BACnet {read.Value.Type} does not match the requested CLR type."), read.TimestampUtc);
    }

    static bool IsKnown(Exception e) => e is PlcException or OperationCanceledException or ObjectDisposedException;
    static PlcError Error(Exception ex) => ex switch
    {
        PlcException p => p.Error,
        ObjectDisposedException => new(PlcErrorKind.Disposed, "BACnet client disposed."),
        _ => new(PlcErrorKind.Cancelled, "BACnet operation cancelled.")
    };

    static PlcReadResult<BacnetValue> Result(BacnetTag tag, PropertyResult item, DateTimeOffset time)
    {
        var value = item.Value;
        if (value?.Data is byte[] bytes) value = value with { Data = bytes.ToArray() };
        if (value?.Data is BacnetBits bits) value = value with { Data = new BacnetBits(bits.Data.ToArray(), bits.BitCount) };
        return new(tag.Id, value, item.Error == null ? PlcQuality.Good : PlcQuality.Bad, item.Error, time);
    }

    Task<PropertyResult> ReadOneAsync(BacnetProperty property, CancellationToken ct) =>
        ExchangeAsync(BacnetWriter.Read, id => BacnetWriter.ReadProperty(id, property), r => r.ReadProperty(property), ct);

    public async Task<PlcWriteResult> WriteAsync(BacnetTag tag, BacnetValue value, byte? priority = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(value);
        try
        {
            tag.Validate();
            // Snapshot mutable input and validate the entire request before entering the transport.
            byte[] frame = BacnetWriter.WriteProperty(0, tag.Property, value, priority);
            await ExchangeAsync(BacnetWriter.Write, id => { frame[8] = id; return frame; },
                r => { r.End(); return true; }, cancellationToken).ConfigureAwait(false);
            return new(tag.Id, PlcWriteOutcome.Confirmed, null, Now);
        }
        catch (Exception ex) when (IsKnown(ex))
        {
            var error = Error(ex);
            var outcome = ex is PlcException { WriteMayHaveExecuted: true } || error is BacnetError { Failure: BacnetFailure.Abort }
                ? PlcWriteOutcome.Unknown : error.Kind == PlcErrorKind.Device ? PlcWriteOutcome.Rejected : PlcWriteOutcome.NotSent;
            return new(tag.Id, outcome, error, Now);
        }
    }

    Task<T> ExchangeAsync<T>(byte service, Func<byte, byte[]> encode, Func<BacnetReader, T> decode, CancellationToken ct) =>
        _session.ExchangeAsync(service == BacnetWriter.Write, async io =>
        {
            byte id = _invoke++;
            await io.SendAsync(encode(id)).ConfigureAwait(false);
            var buffer = new byte[BacnetWriter.MaxApdu + 7];
            for (int i = 0; i < 16; i++)
            {
                int size = await io.ReceiveAsync(buffer).ConfigureAwait(false);
                var reader = new BacnetReader(buffer.AsMemory(0, size));
                if (reader.IsCov || !reader.Match(id, service)) continue;
                return decode(reader);
            }
            throw PlcException.Frame("Too many unrelated BACnet messages.");
        }, ct);

    public async Task<BacnetBatchResult> ReadManyAsync(IReadOnlyList<BacnetTag> tags,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tags);
        if (tags.Count > 256) throw PlcException.Capacity("At most 256 BACnet properties per batch.");
        var input = tags.ToArray();
        var output = new PlcReadResult<BacnetValue>[input.Length];
        var indices = new Dictionary<BacnetProperty, List<int>>();
        for (int i = 0; i < input.Length; i++)
        {
            var tag = input[i];
            ArgumentNullException.ThrowIfNull(tag);
            try
            {
                tag.Validate();
                if (!indices.TryGetValue(tag.Property, out var slots)) indices[tag.Property] = slots = [];
                slots.Add(i);
            }
            catch (PlcException e) { output[i] = Result(tag, new(null, e.Error), Now); }
        }
        PlcError? stopped = null;
        bool multiple = _options.UseReadPropertyMultiple;
        void Deliver(BacnetProperty key, PropertyResult value)
        {
            var now = Now;
            foreach (int slot in indices[key]) output[slot] = Result(input[slot], value, now);
        }

        async Task ReadChunk(BacnetProperty[] chunk)
        {
            if (stopped == null)
            {
                try
                {
                    if (chunk.Length == 1)
                        Deliver(chunk[0], await ReadOneAsync(chunk[0], cancellationToken).ConfigureAwait(false));
                    else if (multiple)
                    {
                        var values = await ExchangeAsync(BacnetWriter.ReadMultiple, id => BacnetWriter.Multiple(id, chunk),
                            reader => reader.Multiple(chunk), cancellationToken).ConfigureAwait(false);
                        foreach (var key in chunk) Deliver(key, values[key]);
                    }
                    else
                        foreach (var key in chunk) await ReadChunk([key]).ConfigureAwait(false);
                    return;
                }
                catch (PlcException ex) when (chunk.Length > 1 &&
                    ex.Error is BacnetError { Failure: BacnetFailure.Reject, Code: 9 })
                {
                    multiple = false;
                    foreach (var key in chunk) await ReadChunk([key]).ConfigureAwait(false);
                    return;
                }
                catch (PlcException ex) when (chunk.Length > 1 &&
                    ex.Error is BacnetError { Failure: BacnetFailure.Abort, Code: 1 or 4 or 11 })
                {
                    int half = chunk.Length / 2;
                    await ReadChunk(chunk[..half]).ConfigureAwait(false);
                    await ReadChunk(chunk[half..]).ConfigureAwait(false);
                    return;
                }
                catch (Exception ex) when (IsKnown(ex))
                {
                    var error = Error(ex);
                    if (error.Kind != PlcErrorKind.Device) stopped = error;
                    foreach (var key in chunk) Deliver(key, new(null, error));
                    return;
                }
            }
            foreach (var key in chunk) Deliver(key, new(null, stopped));
        }

        // A separate object, property and array index consume at most 16 octets per entry.
        int count = Math.Min(_options.MaxPropertiesPerRequest, (BacnetWriter.MaxApdu - 4) / 16);
        foreach (var chunk in indices.Keys.Chunk(count)) await ReadChunk(chunk).ConfigureAwait(false);
        return new(output);
    }

    public Task<BacnetCovSubscription> SubscribeCovAsync(BacnetObjectId target, uint lifetimeSeconds = 300,
        int capacity = 32, CancellationToken cancellationToken = default)
    {
        _ = target.Packed;
        if (lifetimeSeconds is < 1 or > 28800) throw new ArgumentOutOfRangeException(nameof(lifetimeSeconds));
        if (capacity is < 1 or > 256) throw new ArgumentOutOfRangeException(nameof(capacity));
        return _subscriptions.RunAsync(async ct =>
        {
            if (State is not (PlcConnectionState.Open or PlcConnectionState.Communicating))
                throw new PlcException(new(PlcErrorKind.Disconnected, "Connect before subscribing."));
            lock (_active)
            {
                if (_active.Count >= _options.MaxSubscriptions) throw PlcException.Capacity("Too many COV subscriptions.");
            }
            var subscription = new BacnetCovSubscription(++_nextProcess, _options, target, lifetimeSeconds, capacity,
                _session.Clock, watch => { lock (_active) _active.Remove(watch); });
            lock (_active) _active.Add(subscription);
            try
            {
                await subscription.StartAsync(_openCov, ct).ConfigureAwait(false);
                _covConfirmed = true;
                return subscription;
            }
            catch
            {
                await subscription.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }, _options.Connection.TransactionTimeout, cancellationToken);
    }
}
