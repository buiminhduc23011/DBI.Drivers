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
        if (!Enum.IsDefined(options.Frame)) throw new ArgumentOutOfRangeException(nameof(options.Frame));
        if (!Enum.IsDefined(options.Transport)) throw new ArgumentOutOfRangeException(nameof(options.Transport));
        if (options.Transport == McTransport.Udp)
        {
            if (options.Frame != McFrame.Binary3E) throw new ArgumentException("Only binary 3E datagrams are implemented.");
            services ??= new();
            if (services.OpenStream is null)
                services = services with { OpenStream = ct => DatagramStream.OpenAsync(options.Connection, true, ct) };
        }
        if (options.Frame == McFrame.Binary1E && options.Route != new McRoute())
            throw new ArgumentException("1E only supports the direct route.");
        _options = options.Frame == McFrame.Ascii3EOctal
            ? options with { Limits = new(Math.Min(480, options.Limits.Words), Math.Min(1792, options.Limits.Bits), 0) }
            : options;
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
            if (_options.Frame == McFrame.Ascii3EOctal)
                return await McAscii.RoundTripAsync(io, request, bits, count).ConfigureAwait(false);
            byte[] data = await RoundTripAsync(io, request, Size(bits, count)).ConfigureAwait(false);
            return McBinary.Decode(data, bits, count);
        }, cancellationToken);
    }

    /// <summary>Bit elements must be 0 or 1. A lost acknowledgment is reported on PlcException.WriteMayHaveExecuted.</summary>
    public Task WriteAsync(McDevice device, bool bits, ushort[] values, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        byte[] request = Batch(device, bits, values.Length, values);
        if (_options.Frame == McFrame.Ascii3EOctal)
            return _session.ExchangeAsync(true, io => McAscii.RoundTripAsync(io, request, bits, 0), cancellationToken);
        return _session.ExchangeAsync(true, io => RoundTripAsync(io, request, 0), cancellationToken);
    }

    static int Size(bool bits, int count) => bits ? (count + 1) / 2 : 2 * count;

    Task<byte[]> RoundTripAsync(WireExchange io, byte[] request, int expected) =>
        _options.Frame == McFrame.Binary1E
            ? Mc1E.RoundTripAsync(io, request, expected)
            : McBinary.RoundTripAsync(io, request, expected, _options.Frame == McFrame.Binary4E, _options.Transport == McTransport.Udp);

    byte[] Batch(McDevice device, bool bits, int count, ushort[]? values)
    {
        if (count < 1 || count > (bits ? Limits.Bits : Limits.Words)) throw PlcException.Capacity("MC point limit exceeded.");
        device.Check(count);
        if (_options.Frame == McFrame.Ascii3EOctal) return McAscii.Request(_options, device, bits, count, values);
        if (_options.Frame == McFrame.Binary1E) return Mc1E.Request(device, bits, count, _options.MonitoringTimer, values);
        var payload = new byte[6 + (values is null ? 0 : Size(bits, count))];
        McBinary.PutDevice(payload, 0, device);
        McBinary.Put16(payload, 4, (ushort)count);
        if (values is not null) McBinary.PutValues(payload, 6, bits, values);
        return McBinary.Request(_options, values is null ? (ushort)0x0401 : (ushort)0x1401, bits ? (ushort)1 : (ushort)0, payload);
    }

    public Task<McRandomResult> ReadRandomAsync(IReadOnlyList<McDevice> words, IReadOnlyList<McDevice> doubleWords,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(words);
        if (_options.Frame is McFrame.Binary1E or McFrame.Ascii3EOctal)
            throw PlcException.Unsupported("0403 requires binary 3E or 4E.");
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
            byte[] bytes = await RoundTripAsync(io, request, n * 2 + m * 4).ConfigureAwait(false);
            var result = new McRandomResult(new ushort[n], new uint[m]);
            for (int i = 0; i < n; i++) result.Words[i] = McBinary.Get16(bytes, i * 2);
            for (int i = 0; i < m; i++) result.DoubleWords[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(n * 2 + i * 4));
            return result;
        }, cancellationToken);
    }
}
