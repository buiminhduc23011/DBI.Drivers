using DBI.Drivers.Modbus.Profiles;
using DBI.Drivers.Modbus.Server;

namespace DBI.Drivers.FactoryIO.Modbus;

public sealed record FactoryIOSnapshot(bool?[] DigitalInputs, bool[] DigitalOutputs,
    ushort?[] RegisterInputs, ushort[] RegisterOutputs);

/// <summary>Store for a ModbusTcpServer when Factory I/O runs its Modbus TCP/IP Client driver.</summary>
public sealed class FactoryIOProcessImage : IModbusStore
{
    readonly object _sync = new();
    readonly ushort?[] _sensors;
    readonly ushort?[] _analogSensors;
    readonly ushort[] _actuators;
    readonly ushort[] _analogActuators;
    public FactoryIOMapping Mapping { get; }

    public FactoryIOProcessImage(FactoryIOMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        mapping.Validate(factoryIsClient: true);
        Mapping = mapping;
        _sensors = new ushort?[mapping.DigitalInputs.Count];
        _analogSensors = new ushort?[mapping.RegisterInputs.Count];
        _actuators = new ushort[mapping.DigitalOutputs.Count];
        _analogActuators = new ushort[mapping.RegisterOutputs.Count];
    }

    public void SetDigitalOutput(int channel, bool value)
    {
        if ((uint)channel >= _actuators.Length) throw new ArgumentOutOfRangeException(nameof(channel));
        lock (_sync) _actuators[channel] = value ? (ushort)1 : (ushort)0;
    }

    public void SetRegisterOutput(int channel, ushort value)
    {
        if ((uint)channel >= _analogActuators.Length) throw new ArgumentOutOfRangeException(nameof(channel));
        lock (_sync) _analogActuators[channel] = value;
    }

    public FactoryIOSnapshot Snapshot()
    {
        lock (_sync) return new(Array.ConvertAll(_sensors, x => x.HasValue ? (bool?)(x.Value == 1) : null),
            Array.ConvertAll(_actuators, x => x == 1), [.. _analogSensors], [.. _analogActuators]);
    }

    public void InvalidateInputs()
    {
        lock (_sync)
        {
            Array.Clear(_sensors);
            Array.Clear(_analogSensors);
        }
    }

    bool IModbusStore.TryRead(ModbusTable table, ushort start, Span<ushort> destination)
    {
        bool bits = table is ModbusTable.Coils or ModbusTable.DiscreteInputs;
        var output = bits ? Mapping.DigitalOutputs : Mapping.RegisterOutputs;
        if (ToTable(output.Table) != table || !output.Contains(start, destination.Length)) return false;
        var values = bits ? _actuators : _analogActuators;
        lock (_sync) values.AsSpan(start - output.Offset, destination.Length).CopyTo(destination);
        return true;
    }

    bool IModbusStore.TryWrite(ModbusTable table, ushort start, ReadOnlySpan<ushort> values)
    {
        bool bits = table == ModbusTable.Coils;
        var input = bits ? Mapping.DigitalInputs : Mapping.RegisterInputs;
        if (ToTable(input.Table) != table || !input.Contains(start, values.Length)) return false;
        if (bits)
            foreach (ushort v in values)
                if (v > 1) return false;
        var target = bits ? _sensors : _analogSensors;
        lock (_sync)
            for (int i = 0; i < values.Length; i++) target[start - input.Offset + i] = values[i];
        return true;
    }

    static ModbusTable ToTable(ModbusArea area) => area switch
    {
        ModbusArea.Coil => ModbusTable.Coils, ModbusArea.DiscreteInput => ModbusTable.DiscreteInputs,
        ModbusArea.HoldingRegister => ModbusTable.HoldingRegisters, ModbusArea.InputRegister => ModbusTable.InputRegisters,
        _ => throw new ArgumentOutOfRangeException(nameof(area))
    };
}
