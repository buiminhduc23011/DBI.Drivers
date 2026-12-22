using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;

namespace DBI.Drivers.Panasonic;

public enum PanasonicCpu { Fp0rC14, Fp0rC32, FpXC14, FpXC30, Fp7Cps3Re, Fp7Cps4Re }
public enum MewtocolHeader { Standard, Extended }

public sealed record MewtocolOptions(PlcSessionOptions Connection, PanasonicCpu Cpu, byte Station, WordOrder WordOrder)
{
    public MewtocolHeader Header { get; init; }
}

/// <summary>MEWTOCOL-COM with one frame per command and reply. No global writes or implicit protocol selection.</summary>
public sealed class MewtocolClient : WireRegisterClient
{
    readonly MewtocolOptions _options;
    int FrameSize => _options.Header == MewtocolHeader.Standard ? 118 : 2048;

    public MewtocolClient(MewtocolOptions options, PlcSessionServices? services = null)
        : base(new(ByteOrder.LittleEndian, options.WordOrder), options.Connection, services)
    {
        if (!Enum.IsDefined(options.Cpu) || !Enum.IsDefined(options.Header) ||
            options.Station is 0 or > 99)
            throw new ArgumentException("Invalid MEWTOCOL-COM options.");
        if (options.Connection is PlcConnectionOptions &&
            (options.Cpu is not (PanasonicCpu.Fp7Cps3Re or PanasonicCpu.Fp7Cps4Re) || options.Station != 1))
            throw new ArgumentException("Direct TCP requires FP7 integrated LAN and station 01.");
        _options = options;
    }

    protected override RegisterLocation Resolve(PlcTagRequest tag, int units, bool write) =>
        PanasonicAddress.Resolve(_options.Cpu, tag, units, write);

    protected override int MaxRead(RegisterLocation location) => location.Bits ? 8 : (FrameSize - 9) / 4;
    protected override int MaxWrite(RegisterLocation location) => location.Bits ? 8 : (FrameSize - 20) / 4;

    protected override Task<ushort[]> ReadBlockAsync(RegisterLocation location, int units, CancellationToken ct) =>
        ExchangeAsync(location, units, null, ct);

    protected override Task WriteBlockAsync(RegisterLocation location, ushort[] values, CancellationToken ct) =>
        ExchangeAsync(location, values.Length, values, ct);

    Task<ushort[]> ExchangeAsync(RegisterLocation location, int count, ushort[]? values, CancellationToken ct)
    {
        var command = new MewtocolFrame(_options, location, count, values);
        byte[] request = command.Encode();
        if (request.Length > FrameSize) throw PlcException.Capacity("MEWTOCOL-COM frame is too long.");
        return Session.ExchangeAsync(values != null, async io =>
        {
            await io.SendAsync(request).ConfigureAwait(false);
            var line = await io.ReadLineAsync(FrameSize, "\r"u8.ToArray()).ConfigureAwait(false);
            return command.Decode(line);
        }, ct);
    }
}
