using System.Buffers.Binary;
using System.Threading.Channels;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;

namespace DBI.Drivers.McProtocol;

/// <summary>Low-level MC device access. The caller selects the target's device codes, units and address ranges.</summary>
public sealed class McProtocolClient : IAsyncDisposable, IPlcTrafficSource
{
    readonly McOptions _options;
    readonly WireSession _session;
    public PlcConnectionState State => _session.State;
    public ChannelReader<PlcTraffic>? Traffic => _session.Traffic;
    public McLimits Limits => _options.Limits;

    public McProtocolClient(McOptions options, PlcSessionServices? services = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Route);
        ArgumentNullException.ThrowIfNull(options.Limits);
        options.Route.Validate();
        options.Limits.Validate();
        _options = options;
        _session = new(options.Connection, services);
    }

    public Task ConnectAsync(CancellationToken cancellationToken = default) => _session.ConnectAsync(cancellationToken);
    public Task DisconnectAsync(CancellationToken cancellationToken = default) => _session.DisconnectAsync(cancellationToken);
    public ValueTask DisposeAsync() => _session.DisposeAsync();

    public Task<ushort[]> ReadAsync(McDevice device, bool bits, int count, CancellationToken cancellationToken = default)
    {
        byte[] request = Batch(device, bits, count, null);
        return _session.ExchangeAsync(false, async io =>
        {
            byte[] data = await McBinary.RoundTripAsync(io, request, Size(bits, count)).ConfigureAwait(false);
            return McBinary.Decode(data, bits, count);
        }, cancellationToken);
    }

    /// <summary>Bit elements must be 0 or 1. A lost acknowledgment is reported on PlcException.WriteMayHaveExecuted.</summary>
    public Task WriteAsync(McDevice device, bool bits, ushort[] values, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        byte[] request = Batch(device, bits, values.Length, values);
        return _session.ExchangeAsync(true, io => McBinary.RoundTripAsync(io, request, 0), cancellationToken);
    }

    static int Size(bool bits, int count) => bits ? (count + 1) / 2 : 2 * count;

    byte[] Batch(McDevice device, bool bits, int count, ushort[]? values)
    {
        if (count < 1 || count > (bits ? Limits.Bits : Limits.Words)) throw PlcException.Capacity("MC point limit exceeded.");
        device.Check(count);
        var payload = new byte[6 + (values is null ? 0 : Size(bits, count))];
        McBinary.PutDevice(payload, 0, device);
        McBinary.Put16(payload, 4, (ushort)count);
        if (values is not null)
        {
            for (int i = 0; i < count; i++)
            {
                if (!bits) McBinary.Put16(payload, 6 + 2 * i, values[i]);
                else
                {
                    if (values[i] > 1) throw PlcException.Conversion("Expected bit state 0 or 1.");
                    payload[6 + i / 2] |= (byte)(values[i] << (i % 2 == 0 ? 4 : 0));
                }
            }
        }
        return McBinary.Request(_options, values is null ? (ushort)0x0401 : (ushort)0x1401, bits ? (ushort)1 : (ushort)0, payload);
    }

    public Task<McRandomResult> ReadRandomAsync(IReadOnlyList<McDevice> words, IReadOnlyList<McDevice> doubleWords,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(doubleWords);
        int n = words.Count, m = doubleWords.Count;
        if (n + (long)m < 1 || n + (long)m > Limits.RandomPoints) throw PlcException.Capacity("Invalid random read count.");
        var payload = new byte[2 + 4 * (n + m)];
        payload[0] = (byte)n;
        payload[1] = (byte)m;
        for (int i = 0; i < n + m; i++)
        {
            var device = i < n ? words[i] : doubleWords[i - n];
            device.Check(i < n ? 1 : 2);
            McBinary.PutDevice(payload, 2 + 4 * i, device);
        }
        var request = McBinary.Request(_options, 0x0403, 0, payload);
        return _session.ExchangeAsync(false, async io =>
        {
            byte[] bytes = await McBinary.RoundTripAsync(io, request, n * 2 + m * 4).ConfigureAwait(false);
            var result = new McRandomResult(new ushort[n], new uint[m]);
            for (int i = 0; i < n; i++) result.Words[i] = McBinary.Get16(bytes, i * 2);
            for (int i = 0; i < m; i++) result.DoubleWords[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(n * 2 + i * 4));
            return result;
        }, cancellationToken);
    }
}
