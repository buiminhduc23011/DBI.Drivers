using System.Threading.Channels;

namespace DBI.Drivers.Core.Registers;

/// <summary>Shared read planner for contiguous register protocols. Each instance owns one endpoint and station.</summary>
public abstract class RegisterClient : IPlcClient, IPlcTrafficSource
{
    readonly RegisterCodec _codec;
    protected TimeProvider Clock { get; }
    protected RegisterClient(RegisterCodec codec, TimeProvider clock) => (_codec, Clock) = (codec, clock);

    public abstract PlcConnectionState State { get; }
    public abstract ChannelReader<PlcTraffic>? Traffic { get; }
    public virtual DriverCapabilities Capabilities => DriverCapabilities.Read | DriverCapabilities.Write |
        DriverCapabilities.BatchRead | DriverCapabilities.Traffic;
    public abstract Task ConnectAsync(CancellationToken cancellationToken = default);
    public abstract Task DisconnectAsync(CancellationToken cancellationToken = default);
    public abstract ValueTask DisposeAsync();

    /// <summary>Must validate the complete span, permissions and unit before any I/O.</summary>
    protected abstract RegisterLocation Resolve(PlcTagRequest tag, int units, bool write);
    protected abstract int MaxRead(RegisterLocation location);
    protected abstract int MaxWrite(RegisterLocation location);
    protected abstract Task<ushort[]> ReadBlockAsync(RegisterLocation location, int units, CancellationToken ct);
    protected abstract Task WriteBlockAsync(RegisterLocation location, ushort[] values, CancellationToken ct);

    public async Task<PlcReadResult<T>> ReadAsync<T>(PlcTagRequest tag, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tag);
        try
        {
            if (typeof(T) != RegisterCodec.ValueType(tag) && typeof(T) != typeof(object))
                throw PlcException.Conversion("Requested type does not match tag.");
            var item = (await ReadManyAsync([tag], cancellationToken).ConfigureAwait(false)).Results[0];
            return new(tag.Id, item.IsGood ? (T)item.Value! : default, item.Quality, item.Error, item.TimestampUtc);
        }
        catch (PlcException ex) { return new(tag.Id, default, PlcQuality.Bad, ex.Error, Clock.GetUtcNow()); }
    }

    public async Task<PlcWriteResult> WriteAsync<T>(PlcTagRequest tag, T value, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tag);
        try
        {
            int units = RegisterCodec.Units(tag);
            var location = Resolve(tag, units, true);
            if (units > MaxWrite(location)) throw PlcException.Capacity("Write exceeds a single request.");
            var words = _codec.Encode(tag, value);
            cancellationToken.ThrowIfCancellationRequested();
            await WriteBlockAsync(location, words, cancellationToken).ConfigureAwait(false);
            return new(tag.Id, PlcWriteOutcome.Confirmed, null, Clock.GetUtcNow());
        }
        catch (Exception ex) when (ex is PlcException or OperationCanceledException or ObjectDisposedException)
        {
            var error = Classify(ex);
            var outcome = ex is PlcException { WriteMayHaveExecuted: true } ? PlcWriteOutcome.Unknown :
                error.Kind == PlcErrorKind.Device ? PlcWriteOutcome.Rejected : PlcWriteOutcome.NotSent;
            return new(tag.Id, outcome, error, Clock.GetUtcNow());
        }
    }

    public async Task<BatchReadResult> ReadManyAsync(IReadOnlyList<PlcTagRequest> tags, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tags);
        if (tags.Count > RegisterPlanner.MaxTags) throw PlcException.Capacity("Too many tags.");
        var input = tags.ToArray();
        var results = new PlcReadResult<object>[input.Length];
        var buffers = new ushort[input.Length][];
        var slices = new List<RegisterSlice>();
        int total = 0;
        PlcReadResult<object> Bad(int i, PlcError e) => new(input[i].Id, null, PlcQuality.Bad, e, Clock.GetUtcNow());

        for (int i = 0; i < input.Length; i++)
        {
            var tag = input[i];
            int units;
            RegisterLocation location;
            try
            {
                units = RegisterCodec.Units(tag);
                location = Resolve(tag, units, false);
            }
            catch (PlcException ex)
            {
                results[i] = Bad(i, ex.Error);
                continue;
            }
            total = checked(total + units);
            if (total > RegisterPlanner.MaxUnits) throw PlcException.Capacity("Batch memory limit exceeded.");
            buffers[i] = new ushort[units];
            slices.Add(new(i, location, units));
        }

        var chunks = RegisterPlanner.Plan(slices, MaxRead);
        PlcError? stopped = null;
        foreach (var chunk in chunks)
        {
            ushort[]? values = null;
            var error = stopped;
            if (error is null)
            {
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    values = await ReadBlockAsync(chunk.Location, chunk.Count, cancellationToken).ConfigureAwait(false);
                    if (values.Length != chunk.Count) throw PlcException.Frame("Incomplete block.");
                }
                catch (Exception ex) when (ex is PlcException or OperationCanceledException or ObjectDisposedException)
                {
                    error = Classify(ex);
                    if (error.Kind is not PlcErrorKind.Device) stopped = error;
                }
            }
            foreach (var slice in chunk.Slices)
            {
                int i = slice.Index;
                if (results[i] is not null) continue;
                if (error is not null)
                {
                    results[i] = Bad(i, error);
                    continue;
                }
                int offset = (slice.Location.Start - chunk.Location.Start) / chunk.Location.Stride;
                int from = Math.Max(offset, 0);
                int to = Math.Max(-offset, 0);
                int take = Math.Min(chunk.Count - from, slice.Units - to);
                Array.Copy(values!, from, buffers[i], to, take);
                if (to + take == slice.Units)
                {
                    try
                    {
                        var decoded = _codec.Decode(input[i], buffers[i]);
                        results[i] = new(input[i].Id, decoded, PlcQuality.Good, null, Clock.GetUtcNow());
                    }
                    catch (PlcException ex) { results[i] = Bad(i, ex.Error); }
                }
            }
        }
        return new(results);
    }

    static PlcError Classify(Exception error) => error switch
    {
        PlcException p => p.Error,
        OperationCanceledException => new(PlcErrorKind.Cancelled, "Operation cancelled."),
        _ => new(PlcErrorKind.Disposed, "Client disposed.")
    };
}
