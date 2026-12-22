using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;
using DBI.Drivers.Core.Transport;

namespace DBI.Drivers.Keyence;

public sealed class KeyenceHostLinkClient : WireRegisterClient
{
    readonly KeyenceModel _model;
    readonly int _limit;

    /// <param name="pointLimit">Application cap per command. Lower it for a more restricted device.</param>
    public KeyenceHostLinkClient(KeyenceModel model, PlcConnectionOptions connection, PlcSessionServices? services = null,
        int pointLimit = 16) : base(new(ByteOrder.LittleEndian, WordOrder.LowFirst), connection, services)
    {
        if (!Enum.IsDefined(model)) throw new ArgumentOutOfRangeException(nameof(model));
        if (pointLimit is < 1 or > 32) throw new ArgumentOutOfRangeException(nameof(pointLimit));
        _model = model;
        _limit = pointLimit;
    }

    protected override RegisterLocation Resolve(PlcTagRequest tag, int units, bool write)
        => KeyenceAddress.Parse(_model, tag, write);

    protected override int MaxRead(RegisterLocation location) => _limit;
    protected override int MaxWrite(RegisterLocation location) => _limit;

    protected override Task<ushort[]> ReadBlockAsync(RegisterLocation location, int units, CancellationToken ct)
    {
        var bytes = HostLinkCodec.Request(location, units, null);
        return Session.ExchangeAsync(false, io => HostLinkCodec.ExchangeAsync(io, bytes, location.Bits, units), ct);
    }

    protected override Task WriteBlockAsync(RegisterLocation location, ushort[] values, CancellationToken ct)
    {
        var bytes = HostLinkCodec.Request(location, values.Length, values);
        return Session.ExchangeAsync(true, io => HostLinkCodec.ExchangeAsync(io, bytes, location.Bits, 0), ct);
    }
}
