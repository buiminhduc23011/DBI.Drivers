using System.Globalization;
using DBI.Drivers.Core;

namespace DBI.Drivers.Modbus.Profiles;

public enum ModbusArea : byte { Coil = 1, DiscreteInput = 2, HoldingRegister = 3, InputRegister = 4 }

/// <summary>Zero-based address. Window separates bank, access and model-specific batch boundaries.</summary>
public readonly record struct ModbusPoint(ModbusArea Area, int Address, string Window = "");

/// <summary>Model limits may reduce the Modbus PDU maxima. A write never spans multiple PDUs.</summary>
public sealed record ModbusLimits(int ReadBits = 2000, int ReadWords = 125, int WriteBits = 1968, int WriteWords = 123)
{
    internal void Validate()
    {
        if (ReadBits is < 1 or > 2000 || ReadWords is < 1 or > 125 ||
            WriteBits is < 1 or > 1968 || WriteWords is < 1 or > 123)
            throw new ArgumentOutOfRangeException(nameof(ModbusLimits));
    }
}

public interface IModbusProfile
{
    WordOrder WordOrder { get; }
    ModbusLimits Limits => new();
    ModbusPoint Resolve(PlcTagRequest tag, int units, bool write);
}

internal interface IModbusTransportProfile
{
    int MinimumRtuGapMs => 0;
    void ValidateTransport(byte unit, ModbusSerialMode? mode);
}

public sealed class ModbusPduProfile(WordOrder wordOrder) : IModbusProfile
{
    public WordOrder WordOrder { get; } = wordOrder;

    public ModbusPoint Resolve(PlcTagRequest tag, int units, bool write)
    {
        var text = tag.Address;
        if (text.Length < 3 || !int.TryParse(text.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var index) ||
            text.AsSpan(2).ContainsAnyExceptInRange('0', '9'))
            throw PlcException.Address("Expected CO, DI, HR or IR and a decimal PDU address.");
        ModbusArea area = text[..2].ToUpperInvariant() switch
        {
            "CO" => ModbusArea.Coil, "DI" => ModbusArea.DiscreteInput,
            "HR" => ModbusArea.HoldingRegister, "IR" => ModbusArea.InputRegister,
            _ => throw PlcException.Address("Unknown Modbus area.")
        };
        return new(area, index);
    }
}
