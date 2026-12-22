using System.Globalization;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;

namespace DBI.Drivers.LS;

public enum LsCpu { XgkCpuH, XgkCpuS, XgiCpuH, XgbXbcH, XgbXecH }

/// <summary>Direct XGT variables. The numeric offset is in the named unit, including X for a linear bit.</summary>
public readonly record struct LsAddress(string Area, char Unit, int Offset)
{
    public static LsAddress Parse(LsCpu cpu, string address, int count = 1, bool write = false)
    {
        if (!Enum.IsDefined(cpu)) throw new ArgumentOutOfRangeException(nameof(cpu));
        if (string.IsNullOrEmpty(address) || address.Length > 16 || count < 1 ||
            address.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('%' or '.')))
            throw PlcException.Address("Expected a direct LS variable.");
        bool iec = cpu is LsCpu.XgiCpuH or LsCpu.XgbXecH;
        string text = address.ToUpperInvariant();
        if (!iec && text[0] != '%') text = "%" + text[0] + "W" + text[1..];
        if (text.Length < 4 || text[0] != '%' || text[2] is not ('B' or 'W' or 'X'))
            throw PlcException.Address("Use a direct % device with an explicit unit.");
        char area = text[1], unit = text[2];
        if (iec && area is 'I' or 'Q')
        {
            var parts = text[3..].Split('.');
            if (unit != 'W' || parts.Length != 3 || (area == 'I' && write))
                throw PlcException.Address("Expected an accessible I/O word at rack.slot.word.");
            int rack = Decimal(parts[0]), slot = Decimal(parts[1]), word = Decimal(parts[2]);
            if (rack >= (cpu == LsCpu.XgiCpuH ? 128 : 16) || slot > 15 || count > 4 - word)
                throw PlcException.Address("LS I/O outside module boundary.");
            return new(FormattableString.Invariant($"{area}W{rack}.{slot}."), unit, word);
        }
        int words = (cpu, area) switch
        {
            (LsCpu.XgkCpuH, 'D') => 32768,
            (LsCpu.XgkCpuS, 'D') => 20000,
            (LsCpu.XgkCpuH or LsCpu.XgkCpuS, 'P' or 'M' or 'K' or 'F') => 2048,
            (LsCpu.XgiCpuH, 'M') => 131072,
            (LsCpu.XgiCpuH, 'R') => 32768,
            (LsCpu.XgiCpuH, 'W') => 65536,
            (LsCpu.XgbXbcH, 'D') => 10240,
            (LsCpu.XgbXbcH, 'M' or 'P' or 'F') => 1024,
            (LsCpu.XgbXbcH, 'K') => 4096,
            (LsCpu.XgbXecH, 'M') => 8192,
            (LsCpu.XgbXecH, 'W') => 10240,
            _ => throw PlcException.Address("Area not supported by the selected LS CPU.")
        };
        if (write && area == 'F' || unit == 'X' && area is 'D' or 'W' or 'R' ||
            unit == 'B' && area is 'W' or 'R')
            throw PlcException.Address("Invalid LS unit or read-only flag.");
        int offset = Decimal(text[3..]);
        int size = words * (unit == 'X' ? 16 : unit == 'B' ? 2 : 1);
        if (count > size - offset) throw PlcException.Address("LS span exceeds configured memory.");
        return new(area.ToString(), unit, offset);
    }

    static int Decimal(string text) =>
        text.All(char.IsAsciiDigit) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n)
            ? n : throw PlcException.Address("Expected decimal LS offset.");

    internal static string Variable(RegisterLocation location, int offset = 0, bool continuous = false)
    {
        string area = location.Area;
        int n = location.Start + offset;
        if (area.Length > 1) return "%" + area + n.ToString(CultureInfo.InvariantCulture);
        string unit = location.Bits ? "X" : continuous ? "B" : "W";
        return "%" + area + unit + (continuous ? n * 2 : n).ToString(CultureInfo.InvariantCulture);
    }
}

public abstract class LsClient : WireRegisterClient
{
    public LsCpu Cpu { get; }

    private protected LsClient(LsCpu cpu, WordOrder order, PlcSessionOptions connection, PlcSessionServices? services)
        : base(new(ByteOrder.LittleEndian, order), connection, services)
    {
        if (!Enum.IsDefined(cpu)) throw new ArgumentOutOfRangeException(nameof(cpu));
        Cpu = cpu;
    }

    protected override RegisterLocation Resolve(PlcTagRequest tag, int units, bool write)
    {
        var address = LsAddress.Parse(Cpu, tag.Address, units, write);
        bool bit = tag.DataType == PlcDataType.Bool;
        if (address.Unit != (bit ? 'X' : 'W')) throw PlcException.Address("Use X for Bool and W for registers.");
        return new(address.Area, address.Offset, bit);
    }

    protected override Task<ushort[]> ReadBlockAsync(RegisterLocation location, int units, CancellationToken ct) =>
        ExchangeAsync(location, units, null, ct);

    protected override Task WriteBlockAsync(RegisterLocation location, ushort[] values, CancellationToken ct) =>
        ExchangeAsync(location, values.Length, values, ct);

    private protected abstract Task<ushort[]> ExchangeAsync(RegisterLocation location, int count, ushort[]? values,
        CancellationToken ct);
}
