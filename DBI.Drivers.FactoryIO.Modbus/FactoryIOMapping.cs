using System.Globalization;
using DBI.Drivers.Core;
using DBI.Drivers.Modbus.Profiles;

namespace DBI.Drivers.FactoryIO.Modbus;

public sealed record FactoryIOWindow(ModbusArea Table, int Offset, int Count)
{
    internal bool Contains(int address, int units) =>
        units > 0 && address >= Offset && address <= Offset + Count - units;
}

/// <summary>All names use the controller viewpoint. Inputs are sensors. Outputs are actuators.</summary>
public sealed record FactoryIOMapping(
    FactoryIOWindow DigitalInputs, FactoryIOWindow DigitalOutputs,
    FactoryIOWindow RegisterInputs, FactoryIOWindow RegisterOutputs,
    decimal Scale = 1m, bool SignedRegisters = true)
{
    internal void Validate(bool factoryIsClient)
    {
        if (Scale <= 0) throw new ArgumentOutOfRangeException(nameof(Scale));
        Check(DigitalInputs, DigitalOutputs, true);
        Check(RegisterInputs, RegisterOutputs, false);
        if (factoryIsClient && (DigitalInputs.Count > 0 && DigitalInputs.Table != ModbusArea.Coil ||
                                RegisterInputs.Count > 0 && RegisterInputs.Table != ModbusArea.HoldingRegister))
            throw new ArgumentException("A Factory I/O client can only send sensors to coils and holding registers.");
    }

    static void Check(FactoryIOWindow input, FactoryIOWindow output, bool bits)
    {
        foreach (var range in new[] { input, output })
        {
            ArgumentNullException.ThrowIfNull(range);
            if (!Enum.IsDefined(range.Table) || bits != (range.Table is ModbusArea.Coil or ModbusArea.DiscreteInput))
                throw new ArgumentException("Factory I/O window has the wrong table type.");
            if (range.Offset is < 0 or > 65535 || range.Count < 0 || range.Count > (bits ? 256 : 64) ||
                range.Offset + range.Count > 65536) throw new ArgumentOutOfRangeException(nameof(range));
        }
        if (input.Table == output.Table && input.Count > 0 && output.Count > 0 &&
            input.Offset < output.Offset + output.Count && output.Offset < input.Offset + input.Count)
            throw new ArgumentException("Factory I/O input and output windows overlap.");
    }

    /// <summary>Convert an engineering value exactly. Caller must select rounding if quantization is required.</summary>
    public ushort EncodeReal(decimal value)
    {
        if (Scale <= 0) throw new ArgumentOutOfRangeException(nameof(Scale));
        decimal scaled = checked(value * Scale);
        if (decimal.Truncate(scaled) != scaled)
            throw new ArgumentException("Value cannot be represented at this scale.", nameof(value));
        return SignedRegisters ? unchecked((ushort)checked((short)scaled)) : checked((ushort)scaled);
    }

    public decimal DecodeReal(ushort word)
    {
        if (Scale <= 0) throw new ArgumentOutOfRangeException(nameof(Scale));
        return (SignedRegisters ? (decimal)unchecked((short)word) : word) / Scale;
    }
}

/// <summary>Use with ModbusTcpClient when the scene runs the Factory I/O Modbus TCP/IP Server driver.</summary>
public sealed class FactoryIOModbusProfile : IModbusProfile
{
    public FactoryIOMapping Mapping { get; }
    public WordOrder WordOrder => WordOrder.HighFirst; // Only one register per analog value.

    public FactoryIOModbusProfile(FactoryIOMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        mapping.Validate(factoryIsClient: false);
        Mapping = mapping;
    }

    public ModbusPoint Resolve(PlcTagRequest tag, int units, bool write)
    {
        string text = tag.Address;
        if (text.Length < 3 || text.AsSpan(2).ContainsAnyExceptInRange('0', '9') ||
            !int.TryParse(text.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            throw PlcException.Address("Expected DI, DO, AI or AO with a decimal channel index.");
        string group = text[..2].ToUpperInvariant();
        var range = group switch
        {
            "DI" => Mapping.DigitalInputs, "DO" => Mapping.DigitalOutputs,
            "AI" => Mapping.RegisterInputs, "AO" => Mapping.RegisterOutputs,
            _ => throw PlcException.Address("Unknown Factory I/O channel.")
        };
        if (write && (group[1] == 'I' || range.Table is ModbusArea.DiscreteInput or ModbusArea.InputRegister))
            throw PlcException.Address("Channel is not writable from the controller.");
        if (index > range.Count - units) throw PlcException.Address("Factory I/O channel outside the configured window.");
        if (group[0] == 'D' ? tag.DataType != PlcDataType.Bool : tag.DataType is not (PlcDataType.Int16 or PlcDataType.UInt16))
            throw PlcException.Unsupported("Use Bool for digital values or one 16-bit register for each analog value.");
        return new(range.Table, range.Offset + index, group);
    }
}
