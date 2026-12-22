using System.Threading.Channels;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;

namespace DBI.Drivers.EtherNetIP;

public sealed record EtherNetIpOptions(PlcConnectionOptions Connection)
{
    /// <summary>Null for a direct Message Router. Zero explicitly routes to slot 0 via backplane port 1.</summary>
    public byte? BackplaneSlot { get; init; }
    /// <summary>Application ceiling for the entire unconnected message including any route wrapper.</summary>
    public int MaxCipBytes { get; init; } = 500;
}

/// <summary>TCP RegisterSession, unconnected explicit requests and UnregisterSession.</summary>
public sealed class EtherNetIpClient : IAsyncDisposable, IPlcTrafficSource
{
    readonly WireSession _session;
    readonly EtherNetIpOptions _options;
    uint _handle;
    ulong _context;

    public PlcConnectionState State => _session.State;
    public ChannelReader<PlcTraffic>? Traffic => _session.Traffic;
    public DriverCapabilities Capabilities => DriverCapabilities.RawRequest | DriverCapabilities.Traffic;
    public int MaxRequestBytes => _options.BackplaneSlot.HasValue ? (_options.MaxCipBytes - 14) & ~1 : _options.MaxCipBytes;
    public int MaxReplyBytes => _options.MaxCipBytes;
    internal TimeProvider Clock => _session.Clock;

    public EtherNetIpClient(EtherNetIpOptions options, PlcSessionServices? services = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.MaxCipBytes is < 64 or > 500) throw new ArgumentOutOfRangeException(nameof(options.MaxCipBytes));
        if (options.BackplaneSlot > 16) throw new ArgumentOutOfRangeException(nameof(options.BackplaneSlot));
        _options = options;
        _session = new(options.Connection, services, new(RegisterAsync, UnregisterAsync));
    }

    public Task ConnectAsync(CancellationToken cancellationToken = default) => _session.ConnectAsync(cancellationToken);
    public Task DisconnectAsync(CancellationToken cancellationToken = default) => _session.DisconnectAsync(cancellationToken);
    public ValueTask DisposeAsync() => _session.DisposeAsync();

    async Task RegisterAsync(WireExchange io)
    {
        _handle = 0;
        ulong context = ++_context;
        await io.SendAsync(Encapsulation.Frame(Encapsulation.Register, 0, context, [1, 0, 0, 0])).ConfigureAwait(false);
        var result = await Encapsulation.ReceiveAsync(io, Encapsulation.Register, 0, context, 0).ConfigureAwait(false);
        if (!result.Payload.AsSpan().SequenceEqual(new byte[] { 1, 0, 0, 0 }))
            throw PlcException.Frame("Unsupported encapsulation protocol version or options.");
        _handle = result.Handle;
    }

    async Task UnregisterAsync(WireExchange io)
    {
        uint handle = _handle;
        _handle = 0;
        if (handle != 0)
            await io.SendAsync(Encapsulation.Frame(Encapsulation.Unregister, handle, ++_context, [])).ConfigureAwait(false);
    }

    /// <summary>Returns general and extended status. Raw services are never automatically retried.</summary>
    public Task<CipResponse> ExecuteAsync(CipRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        byte[] message = request.Encode(MaxRequestBytes);
        return _session.ExchangeAsync(true, io => ExchangeAsync(io, message), cancellationToken);
    }

    /// <summary>Only the standard read operation is eligible for the configured read retry policy.</summary>
    public Task<CipResponse> GetAttributeAsync(ushort classId, ushort instance, ushort attribute,
        CancellationToken cancellationToken = default)
    {
        byte[] message = new CipRequest(0x0e, CipPath.Logical(classId, instance, attribute)).Encode(MaxRequestBytes);
        return _session.ExchangeAsync(false, io => ExchangeAsync(io, message), cancellationToken);
    }

    // Trusted typed drivers can hold the gate across a complete sequence (e.g. Logix fragments).
    internal Task<T> TransactionAsync<T>(bool write, Func<Func<byte[], Task<CipResponse>>, Task<T>> operation,
        CancellationToken ct) => _session.ExchangeAsync(write, io => operation(message => ExchangeAsync(io, message)), ct);

    async Task<CipResponse> ExchangeAsync(WireExchange io, byte[] message)
    {
        if (message.Length < 2 || message.Length > MaxRequestBytes)
            throw PlcException.Capacity("Invalid CIP message length.");
        byte[] payload = Encapsulation.Pack(message, _options.BackplaneSlot);
        ulong context = ++_context;
        var frame = Encapsulation.Frame(Encapsulation.SendRRData, _handle, context, payload);
        await io.SendAsync(frame).ConfigureAwait(false);
        var result = await Encapsulation.ReceiveAsync(io, Encapsulation.SendRRData, _handle, context,
            MaxReplyBytes).ConfigureAwait(false);
        return Encapsulation.Unpack(result.Payload, message[0], _options.BackplaneSlot.HasValue);
    }
}
