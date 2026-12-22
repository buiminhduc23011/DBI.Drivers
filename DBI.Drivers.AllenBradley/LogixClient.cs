using System.Threading.Channels;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;
using DBI.Drivers.EtherNetIP;

namespace DBI.Drivers.AllenBradley;

/// <summary>Logix symbolic access via unconnected explicit messaging. A tag denotes one typed value or array.</summary>
public sealed class LogixClient : IPlcClient, IPlcTrafficSource
{
    readonly EtherNetIpClient _cip;
    readonly bool _programs;
    readonly Dictionary<string, ushort> _handles;
    const int MaxRequests = 256;
    DateTimeOffset Now => _cip.Clock.GetUtcNow();

    public LogixClient(LogixOptions options, PlcSessionServices? services = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!Enum.IsDefined(options.Controller)) throw new ArgumentOutOfRangeException(nameof(options.Controller));
        if (options.Controller == LogixController.ControlLogix1756 && !options.BackplaneSlot.HasValue)
            throw new ArgumentException("Supply the CPU slot for a 1756 bridge.");
        if (options.Controller == LogixController.CompactLogix5069 && options.BackplaneSlot > 0)
            throw new ArgumentException("Use direct access or slot zero for this CompactLogix profile.");
        _programs = options.EnableProgramTags;
        _handles = new(StringComparer.OrdinalIgnoreCase);
        ArgumentNullException.ThrowIfNull(options.StringHandles);
        foreach (var pair in options.StringHandles)
        {
            LogixAddress.Parse(pair.Key, _programs);
            _handles.Add(pair.Key, pair.Value);
        }
        _cip = new(new(options.Connection)
        {
            BackplaneSlot = options.BackplaneSlot, MaxCipBytes = options.MaxCipBytes
        }, services);
    }

    public PlcConnectionState State => _cip.State;
    public ChannelReader<PlcTraffic>? Traffic => _cip.Traffic;
    public DriverCapabilities Capabilities => DriverCapabilities.Read | DriverCapabilities.Write |
        DriverCapabilities.BatchRead | DriverCapabilities.Traffic;
    public Task ConnectAsync(CancellationToken cancellationToken = default) => _cip.ConnectAsync(cancellationToken);
    public Task DisconnectAsync(CancellationToken cancellationToken = default) => _cip.DisconnectAsync(cancellationToken);
    public ValueTask DisposeAsync() => _cip.DisposeAsync();

    public async Task<PlcReadResult<T>> ReadAsync<T>(PlcTagRequest tag, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tag);
        try
        {
            if (typeof(T) != RegisterCodec.ValueType(tag) && typeof(T) != typeof(object))
                throw PlcException.Conversion("Requested type does not match Logix tag.");
            var result = (await ReadManyAsync([tag], cancellationToken).ConfigureAwait(false)).Results[0];
            return new(tag.Id, result.IsGood ? (T)result.Value! : default, result.Quality, result.Error, result.TimestampUtc);
        }
        catch (PlcException ex) { return new(tag.Id, default, PlcQuality.Bad, ex.Error, Now); }
    }

    public async Task<BatchReadResult> ReadManyAsync(IReadOnlyList<PlcTagRequest> tags, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tags);
        if (tags.Count > 1024) throw PlcException.Capacity("Too many Logix tags.");
        var input = tags.ToArray();
        var output = new PlcReadResult<object>[input.Length];
        var indexes = new Dictionary<PlcTagRequest, List<int>>();
        var groups = new List<List<LogixTag>>();
        var group = new List<LogixTag>();
        int total = 0, requestSize = 8, responseSize = 6;
        for (int i = 0; i < input.Length; i++)
        {
            var request = input[i] ?? throw new ArgumentException("Null Logix tag.", nameof(tags));
            LogixTag tag;
            try
            {
                tag = new(request, _programs, _handles);
                if (tag.ReadSize + (tag.ReplySize > _cip.MaxReplyBytes ? 4 : 0) > _cip.MaxRequestBytes)
                    throw PlcException.Capacity("Path too long for one read.");
            }
            catch (PlcException ex)
            {
                output[i] = new(request.Id, null, PlcQuality.Bad, ex.Error, Now);
                continue;
            }
            total += tag.Size;
            if (total > 262144) throw PlcException.Capacity("Logix batch exceeds 256 KiB.");
            var key = request with { Id = "" };
            if (indexes.TryGetValue(key, out var duplicate))
            {
                duplicate.Add(i);
                continue;
            }
            indexes.Add(key, [i]);
            if (group.Count != 0 && (requestSize + tag.ReadSize + 2 > _cip.MaxRequestBytes ||
                responseSize + tag.ReplySize + 2 > _cip.MaxReplyBytes))
            {
                groups.Add(group);
                group = [];
                requestSize = 8;
                responseSize = 6;
            }
            group.Add(tag);
            requestSize += tag.ReadSize + 2;
            responseSize += tag.ReplySize + 2;
        }
        if (group.Count != 0) groups.Add(group);
        if (groups.Count > MaxRequests) throw PlcException.Capacity("Too many Logix requests.");

        PlcError? stop = null;
        int remaining = MaxRequests;
        foreach (var packet in groups)
        {
            PlcReadResult<object>[] results;
            try
            {
                if (stop != null) throw new PlcException(stop);
                results = await _cip.TransactionAsync(false, async send =>
                {
                    Task<CipResponse> Next(byte[] message)
                    {
                        if (remaining-- <= 0) throw PlcException.Capacity("Too many Logix fragments.");
                        return send(message);
                    }
                    CipResponse[]? parts = null;
                    if (packet.Count > 1)
                    {
                        var reply = await Next(LogixPackets.Pack(packet, _cip.MaxRequestBytes)).ConfigureAwait(false);
                        parts = LogixPackets.Unpack(reply, packet.Count);
                    }
                    var packetResults = new PlcReadResult<object>[packet.Count];
                    for (int i = 0; i < packet.Count; i++)
                    {
                        try
                        {
                            object value = await ReadTagAsync(packet[i], parts?[i], Next).ConfigureAwait(false);
                            packetResults[i] = new(packet[i].Tag.Id, value, PlcQuality.Good, null, Now);
                        }
                        catch (PlcException ex) when (ex.Error.Kind is PlcErrorKind.Device or PlcErrorKind.Conversion)
                        { packetResults[i] = new(packet[i].Tag.Id, null, PlcQuality.Bad, ex.Error, Now); }
                    }
                    return packetResults;
                }, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is PlcException or OperationCanceledException or ObjectDisposedException)
            {
                var error = Classify(ex);
                if (error.Kind != PlcErrorKind.Device) stop = error;
                results = packet.Select(t => new PlcReadResult<object>(t.Tag.Id, null, PlcQuality.Bad, error, Now)).ToArray();
            }
            for (int i = 0; i < packet.Count; i++)
            {
                var slots = indexes[packet[i].Tag with { Id = "" }];
                foreach (int index in slots)
                {
                    var value = results[i].Value;
                    output[index] = results[i] with
                    {
                        Id = input[index].Id, Value = index != slots[0] && value is Array a ? a.Clone() : value
                    };
                }
            }
        }
        return new(output);
    }

    async Task<object> ReadTagAsync(LogixTag tag, CipResponse? embedded, Func<byte[], Task<CipResponse>> send)
    {
        var data = new byte[tag.Size];
        int offset = 0;
        while (true)
        {
            int? fragment = offset != 0 || tag.ReplySize > _cip.MaxReplyBytes ? offset : null;
            var response = embedded ?? await send(tag.ReadRequest(_cip.MaxRequestBytes, fragment)).ConfigureAwait(false);
            embedded = null;
            if (response.GeneralStatus is not (0 or 6) || response.RouteError)
                throw new PlcException(response.Error!);
            var slice = tag.CheckType(response.Data);
            if (slice.IsEmpty || slice.Length > tag.Size - offset || slice.Length % tag.Width != 0)
                throw PlcException.Frame("Invalid Logix fragment size.");
            slice.CopyTo(data.AsMemory(offset));
            offset += slice.Length;
            if (response.IsSuccess)
            {
                if (offset != tag.Size) throw PlcException.Frame("Incomplete Logix payload.");
                return tag.Decode(data);
            }
            if (offset == tag.Size || response.AdditionalStatus.Count != 0)
                throw PlcException.Frame("Inconsistent partial transfer.");
        }
    }

    public async Task<PlcWriteResult> WriteAsync<T>(PlcTagRequest tag, T value, CancellationToken cancellationToken = default)
        => (await WriteCoreAsync(tag, value, false, cancellationToken).ConfigureAwait(false)).Result;

    /// <summary>Explicit opt-in to non-atomic 53h writes. A confirmed prefix is never resent or rolled back.</summary>
    public Task<LogixFragmentWriteResult> WriteFragmentedAsync<T>(PlcTagRequest tag, T value,
        CancellationToken cancellationToken = default) => WriteCoreAsync(tag, value, true, cancellationToken);

    async Task<LogixFragmentWriteResult> WriteCoreAsync(PlcTagRequest request, object? value, bool fragmented, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        int confirmed = 0, total = 0;
        try
        {
            var tag = new LogixTag(request, _programs, _handles);
            total = tag.Size;
            if (!fragmented && tag.WriteSize > _cip.MaxRequestBytes)
                throw PlcException.Capacity("Write exceeds one message. Fragmented writes require explicit opt-in.");
            if (fragmented && tag.Type is 0xc1 or 0x2a0)
                throw PlcException.Unsupported("Use one message for BOOL or STRING.");
            int room = _cip.MaxRequestBytes - tag.ReadSize - tag.TypeBytes - 4;
            int chunk = fragmented ? room / tag.Width * tag.Width : total;
            if (chunk <= 0 || (total + chunk - 1) / chunk > MaxRequests)
                throw PlcException.Capacity("Write exceeds configured fragment limits.");
            var bytes = tag.Encode(value);
            await _cip.TransactionAsync(true, async send =>
            {
                while (confirmed < total)
                {
                    int size = Math.Min(total - confirmed, chunk);
                    var frame = tag.WriteRequest(_cip.MaxRequestBytes, bytes.AsSpan(confirmed, size),
                        fragmented ? confirmed : null);
                    var reply = await send(frame).ConfigureAwait(false);
                    if (!reply.IsSuccess)
                        throw new PlcException(reply.Error!, confirmed != 0 || reply.RouteError || reply.GeneralStatus == 6);
                    if (!reply.Data.IsEmpty) throw PlcException.Frame("Unexpected Logix write reply data.");
                    confirmed += size;
                }
                return true;
            }, ct).ConfigureAwait(false);
            return new(new(request.Id, PlcWriteOutcome.Confirmed, null, Now), confirmed, total);
        }
        catch (Exception ex) when (ex is PlcException or OperationCanceledException or ObjectDisposedException)
        {
            var error = Classify(ex);
            var outcome = confirmed != 0 || ex is PlcException { WriteMayHaveExecuted: true } ? PlcWriteOutcome.Unknown :
                error.Kind == PlcErrorKind.Device ? PlcWriteOutcome.Rejected : PlcWriteOutcome.NotSent;
            return new(new(request.Id, outcome, error, Now), confirmed, total);
        }
    }

    static PlcError Classify(Exception ex) => ex switch
    {
        PlcException p => p.Error,
        OperationCanceledException => new(PlcErrorKind.Cancelled, "Operation cancelled."),
        _ => new(PlcErrorKind.Disposed, "Client disposed.")
    };
}
