using DBI.Drivers.Core;

namespace DBI.Drivers.Modbus.Profiles;

/// <summary>A contiguous device range with a common Modbus table and access policy.</summary>
internal readonly record struct DeviceWindow(ModbusArea Table, int Offset, int EndExclusive, int First = 0, bool ReadOnly = false)
{
    public ModbusPoint Resolve(string name, int i, bool bit, int units, bool write)
    {
        if (units < 1 || i < First || units > EndExclusive - i ||
            bit != (Table is ModbusArea.Coil or ModbusArea.DiscreteInput) || write && ReadOnly)
            throw PlcException.Address($"Invalid span, unit or access for {name}.");
        return new(Table, Offset + (i - First), name + First);
    }
}

internal static class DeviceNotation
{
    public static (string Area, string Suffix) Split(string address)
    {
        if (string.IsNullOrEmpty(address) || address.Length > 32) throw PlcException.Address("Invalid device.");
        int i = 0;
        while (i < address.Length && char.IsAsciiLetter(address[i])) i++;
        if (i == 0 || i == address.Length) throw PlcException.Address("Expected device name and index.");
        return (address[..i].ToUpperInvariant(), address[i..]);
    }

    public static int Number(ReadOnlySpan<char> digits, int radix = 10)
    {
        if (digits.IsEmpty) throw PlcException.Address("Missing index.");
        int value = 0;
        foreach (var c in digits)
        {
            int d = c - '0';
            if (d < 0 || d >= radix || value > (65535 - d) / radix)
                throw PlcException.Address("Invalid digits or index outside device range.");
            value = value * radix + d;
        }
        return value;
    }

    public static int WordBit(string digits)
    {
        int dot = digits.IndexOf('.');
        if (dot < 1) throw PlcException.Address("Expected word.bit.");
        int bit = Number(digits.AsSpan(dot + 1));
        if (bit >= 16) throw PlcException.Address("Bit must be in 0..15.");
        return Number(digits.AsSpan(0, dot)) * 16 + bit;
    }
}
