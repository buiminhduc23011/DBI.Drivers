using System.Globalization;
using DBI.Drivers.Core;

namespace DBI.Drivers.Modbus.Profiles;

public enum ModbusArea : byte { Coil = 1, DiscreteInput = 2, HoldingRegister = 3, InputRegister = 4 }

/// <summary>Zero-based address. Window separates bank, access and model-specific batch boundaries.</summary>
public readonly record struct ModbusPoint(ModbusArea Area, int Address, string Window = "");

public interface IModbusProfile
{
    WordOrder WordOrder { get; }
    ModbusPoint Resolve(PlcTagRequest tag, int units, bool write);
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
