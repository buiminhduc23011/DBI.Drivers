using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;

namespace DBI.Drivers.Fatek;

/// <summary>FBs-20MC. Counts include any installed DI/DO extensions.</summary>
public sealed record FbsOptions(PlcSessionOptions Connection, byte Station)
{
    public int InputCount { get; init; } = 12;
    public int OutputCount { get; init; } = 8;
}

/// <summary>FATEK standard protocol in serial mode or via FBs-CBE in server mode.</summary>
public sealed class FbsClient : WireRegisterClient
{
    readonly FbsOptions _options;

    public FbsClient(FbsOptions options, PlcSessionServices? services = null)
        : base(new(ByteOrder.LittleEndian, WordOrder.LowFirst), options.Connection, services)
    {
        if (options.Connection is not (PlcStreamOptions or PlcConnectionOptions) ||
            options.Station is 0 or 255 || options.InputCount is < 12 or > 256 || options.OutputCount is < 8 or > 256)
            throw new ArgumentException("Invalid FBs-20MC transport, station or I/O allocation.");
        _options = options;
    }

    protected override RegisterLocation Resolve(PlcTagRequest tag, int units, bool write) =>
        FbsAddress.Resolve(_options, tag, units, write);

    protected override int MaxRead(RegisterLocation location) => location.Bits ? 256 : 64;
    protected override int MaxWrite(RegisterLocation location) => MaxRead(location);

    protected override Task<ushort[]> ReadBlockAsync(RegisterLocation location, int units, CancellationToken ct) =>
        ExchangeAsync(location, units, null, ct);

    protected override Task WriteBlockAsync(RegisterLocation location, ushort[] values, CancellationToken ct) =>
        ExchangeAsync(location, values.Length, values, ct);

    Task<ushort[]> ExchangeAsync(RegisterLocation location, int count, ushort[]? values, CancellationToken ct)
    {
        var frame = new FbsFrame(_options.Station, location, count, values);
        byte[] request = frame.Encode();
        return Session.ExchangeAsync(values != null, async io =>
        {
            await io.SendAsync(request).ConfigureAwait(false);
            var reply = await io.ReadLineAsync(265, "\u0003"u8.ToArray()).ConfigureAwait(false);
            return frame.Decode(reply);
        }, ct);
    }
}
