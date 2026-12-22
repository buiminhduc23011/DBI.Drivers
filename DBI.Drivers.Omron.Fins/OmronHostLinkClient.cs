using System.Globalization;
using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;

namespace DBI.Drivers.Omron.Fins;

public sealed record OmronHostLinkOptions(PlcStreamOptions Connection, byte Unit)
{
    public byte ResponseWait10Ms { get; init; }
    public int EmBanks { get; init; }
}

/// <summary>W342 §3-5-3 FINS Host Link FA, directly attached CPU only. The caller supplies a serial stream.</summary>
public sealed class OmronHostLinkClient : FinsMemoryClient
{
    readonly string _prefix;

    public OmronHostLinkClient(OmronHostLinkOptions options, PlcSessionServices? services = null)
        : base(options.Connection, services ?? new(), 538, 534, options.EmBanks)
    {
        if (options.Unit > 31 || options.ResponseWait10Ms > 15)
            throw new ArgumentOutOfRangeException(nameof(options));
        string station = options.Unit.ToString("D2", CultureInfo.InvariantCulture);
        _prefix = $"@{station}FA{options.ResponseWait10Ms:X1}00000000";
    }

    private protected override async Task<byte[]> TransactAsync(WireExchange io, byte[] command)
    {
        // Direct CPU command has a one-character wait followed by ICF, DA2, SA2, SID.
        string body = _prefix + Convert.ToHexString(command);
        var frame = Encoding.ASCII.GetBytes(body + Fcs(body) + "*\r");
        await io.SendAsync(frame).ConfigureAwait(false);
        var line = await io.ReadLineAsync(1115, "\r"u8.ToArray()).ConfigureAwait(false);
        return Decode(line);
    }

    byte[] Decode(byte[] line)
    {
        if (line.Length < 26 || line[^1] != '*' || line.Any(c => c > 127))
            throw PlcException.Frame("Invalid FINS Host Link length or terminator.");
        string data = Encoding.ASCII.GetString(line);
        string body = data[..^3];
        if (!data.AsSpan(^3..^1).SequenceEqual(Fcs(body)) ||
            !body.AsSpan(0, 5).SequenceEqual(_prefix.AsSpan(0, 5)) ||
            !body.AsSpan(5, 10).SequenceEqual("0040000000"))
            throw PlcException.Frame("Invalid Host Link FA unit, FCS or direct CPU route.");
        try { return Convert.FromHexString(body[15..]); }
        catch (FormatException) { throw PlcException.Frame("Invalid Host Link hexadecimal payload."); }
    }

    static string Fcs(string text)
    {
        int value = 0;
        foreach (char c in text) value ^= c;
        return value.ToString("X2", CultureInfo.InvariantCulture);
    }
}
