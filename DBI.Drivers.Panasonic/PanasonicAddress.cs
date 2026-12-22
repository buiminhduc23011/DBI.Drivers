using System.Globalization;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;

namespace DBI.Drivers.Panasonic;

internal static class PanasonicAddress
{
    public static RegisterLocation Resolve(PanasonicCpu cpu, PlcTagRequest tag, int count, bool write)
    {
        string name = tag.Address.ToUpperInvariant();
        bool fp7 = cpu is PanasonicCpu.Fp7Cps3Re or PanasonicCpu.Fp7Cps4Re;
        bool bit = tag.DataType == PlcDataType.Bool;
        if (name.Length < (bit ? 2 : 3) || name.Any(c => !char.IsAsciiLetterOrDigit(c)))
            throw PlcException.Address("Expected an FP contact or word address.");
        string area = name[..(bit ? 1 : 2)];
        int limit = area switch
        {
            "X" or "Y" or "WX" or "WY" => fp7 ? 512 : 110,
            "R" => fp7 ? 1000 : 256, // RCS/RCP carry at most three decimal word digits.
            "WR" => fp7 ? 2048 : 256,
            "L" => fp7 ? 1000 : 128,
            "WL" => fp7 ? 1024 : 128,
            "LD" => fp7 ? 16384 : 256,
            "DT" => cpu switch
            {
                PanasonicCpu.Fp0rC14 => 12313,
                PanasonicCpu.Fp0rC32 => 32763,
                PanasonicCpu.FpXC14 => 12285,
                PanasonicCpu.FpXC30 => 32765,
                PanasonicCpu.Fp7Cps3Re => 90000,
                PanasonicCpu.Fp7Cps4Re => 65536,
                _ => throw new ArgumentOutOfRangeException(nameof(cpu))
            },
            _ => throw PlcException.Address("Unknown FP area or incorrect tag type.")
        };
        if (write && area is "X" or "WX") throw PlcException.Address("FP inputs are read only.");
        var digits = name.AsSpan(area.Length);
        if (digits.Length > (area is "LD" or "DT" ? 5 : 4)) throw PlcException.Address("FP address too long.");
        int index;
        if (bit)
        {
            int last = "0123456789ABCDEF".IndexOf(digits[^1]);
            if (last < 0) throw PlcException.Address("Relay suffix must be hexadecimal.");
            index = (digits.Length > 1 ? Decimal(digits[..^1]) : 0) * 16 + last;
            limit *= 16;
        }
        else index = Decimal(digits);
        if (count > limit - index) throw PlcException.Address("FP span exceeds the profile boundary.");
        return new(area, index, bit);
    }

    static int Decimal(ReadOnlySpan<char> digits) =>
        int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n :
            throw PlcException.Address("Expected a decimal FP word number.");
}
