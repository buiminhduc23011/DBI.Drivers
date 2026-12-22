using System.Globalization;
using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;

namespace DBI.Drivers.LS;

public enum CnetBlockReply { WithBlockCount, ByteCountOnly }

public sealed record CnetOptions(PlcStreamOptions Connection, LsCpu Cpu, WordOrder WordOrder, byte Station)
{
    public bool UseBcc { get; init; } = true;
    public CnetBlockReply BlockReply { get; init; }
}

/// <summary>XGT dedicated Cnet. Supply a newly opened serial stream for each connection.</summary>
public sealed class CnetClient : LsClient
{
    readonly CnetOptions _options;

    public CnetClient(CnetOptions options, PlcSessionServices? services = null)
        : base(options.Cpu, options.WordOrder, options.Connection, services)
    {
        if (options.Station > 31 || !Enum.IsDefined(options.BlockReply))
            throw new ArgumentException("Invalid Cnet station or block reply.");
        _options = options;
    }

    protected override RegisterLocation Resolve(PlcTagRequest tag, int units, bool write)
    {
        var location = base.Resolve(tag, units, write);
        // The XGK Cnet device table cites CPUE. Restrict D to the smaller common range.
        if (location.Area == "D" && location.Start + units > 20000)
            throw PlcException.Address("Cnet D span exceeds the documented range.");
        if (location.Bits && Cpu is LsCpu.XgbXbcH or LsCpu.XgkCpuH or LsCpu.XgkCpuS &&
            location.Start + units > 10)
            throw PlcException.Unsupported("Outside the unambiguous Cnet relay range for this CPU.");
        return location;
    }

    static bool Block(RegisterLocation location) => !location.Bits && location.Area.Length == 1;
    protected override int MaxRead(RegisterLocation location) => Block(location) ? 60 : 16;
    protected override int MaxWrite(RegisterLocation location) => Block(location) ? 57 : 16;

    static string Name(RegisterLocation location, int i)
    {
        if (location.Area.Length > 1) return LsAddress.Variable(location, i);
        string n = (location.Start + i).ToString("D3", CultureInfo.InvariantCulture);
        return "%" + location.Area + (location.Bits ? "X" : "W") + n;
    }

    private protected override Task<ushort[]> ExchangeAsync(RegisterLocation location, int count,
        ushort[]? values, CancellationToken ct)
    {
        bool write = values != null;
        bool block = Block(location) && count > 1;
        var command = new CnetCommand(_options, block, location.Bits, write, count);
        var body = new StringBuilder();
        if (block)
        {
            string name = Name(location, 0);
            body.Append($"{name.Length:X2}{name}{count:X2}");
            if (values != null)
                foreach (ushort value in values) body.Append($"{value:X4}");
        }
        else
        {
            body.Append($"{count:X2}");
            for (int i = 0; i < count; i++)
            {
                string name = Name(location, i);
                body.Append($"{name.Length:X2}{name}");
                if (values != null)
                    body.Append(values[i].ToString(location.Bits ? "X2" : "X4", CultureInfo.InvariantCulture));
            }
        }
        byte[] request = command.Encode(body.ToString());
        return Session.ExchangeAsync(write, async io =>
        {
            await io.SendAsync(request).ConfigureAwait(false);
            return await command.ReceiveAsync(io).ConfigureAwait(false);
        }, ct);
    }
}
