using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;
using DBI.Drivers.Omron.TCP;

namespace DBI.Drivers.Omron.Fins;

public sealed record FinsUdpOptions(PlcConnectionOptions Connection, byte DestinationNode, byte SourceNode)
{
    public byte InitialSid { get; init; }
    public int EmBanks { get; init; }
}

/// <summary>Local-network unicast to a CS1W-ETN21/CJ1W-ETN21 CPU using dynamic UDP port learning.</summary>
public sealed class FinsUdpClient : FinsMemoryClient
{
    readonly FinsUdpOptions _options;
    byte _sid;

    public FinsUdpClient(FinsUdpOptions options, PlcSessionServices? services = null)
        : base(options.Connection, Transport(options, services), 1998, 1994, options.EmBanks)
    {
        _options = options;
        _sid = options.InitialSid;
    }

    static PlcSessionServices Transport(FinsUdpOptions options, PlcSessionServices? services)
    {
        if (options.DestinationNode is 0 or 255 || options.SourceNode is 0 or 255 ||
            options.DestinationNode == options.SourceNode)
            throw new ArgumentException("Use distinct unicast FINS nodes from 1 through 254.");
        services ??= new();
        return services with
        {
            OpenStream = services.OpenStream ?? (ct => DatagramStream.OpenAsync(options.Connection, true, ct))
        };
    }

    private protected override async Task<byte[]> TransactAsync(WireExchange io, byte[] command)
    {
        byte sid = _sid++;
        var header = FinsMessage.BuildFinsHeader(_options.DestinationNode, _options.SourceNode, sid);
        byte[] packet = [.. header, .. command];
        await io.SendAsync(packet).ConfigureAwait(false);
        var buffer = new byte[2013];
        for (int ignored = 0; ignored <= 16; ignored++)
        {
            int n = await io.ReceiveAsync(buffer).ConfigureAwait(false);
            if (n < 10 || n > 2012) throw PlcException.Frame("Invalid FINS/UDP length.");
            if (buffer[9] != sid) continue;
            // W342 §3-3-3 reserves ICF bits 1..5, RSV and GCT for the system on receive.
            if ((buffer[0] & 0xC1) != 0xC0 ||
                !buffer.AsSpan(3, 3).SequenceEqual(header.AsSpan(6, 3)) ||
                !buffer.AsSpan(6, 3).SequenceEqual(header.AsSpan(3, 3)))
                throw PlcException.Frame("Invalid FINS/UDP response route.");
            return buffer[10..n];
        }
        throw PlcException.Frame("Too many uncorrelated FINS/UDP replies.");
    }
}
