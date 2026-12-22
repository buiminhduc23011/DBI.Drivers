namespace DBI.Drivers.Modbus.Server;

public enum ModbusTable { Coils, DiscreteInputs, HoldingRegisters, InputRegisters }

/// <summary>One atomic copy per call. Reject unmapped addresses without changing any value.</summary>
public interface IModbusStore
{
    bool TryRead(ModbusTable table, ushort start, Span<ushort> destination);
    bool TryWrite(ModbusTable table, ushort start, ReadOnlySpan<ushort> values);
}

public sealed record ModbusSnapshot(ushort[] Coils, ushort[] DiscreteInputs, ushort[] HoldingRegisters, ushort[] InputRegisters);

/// <summary>Thread-safe, zero-based image. Local owners can populate inputs. Protocol writes are limited by the processor.</summary>
public sealed class ModbusStore : IModbusStore
{
    readonly object _sync = new();
    readonly ushort[][] _tables;

    public ModbusStore(int coils = 1024, int discreteInputs = 1024, int holdingRegisters = 1024, int inputRegisters = 1024)
    {
        int[] sizes = [coils, discreteInputs, holdingRegisters, inputRegisters];
        if (sizes.Any(n => n is < 0 or > 65536)) throw new ArgumentOutOfRangeException(nameof(coils));
        _tables = sizes.Select(n => new ushort[n]).ToArray();
    }

    bool Fits(ModbusTable table, ushort start, int length) => (uint)table < 4 && length > 0 &&
        length <= _tables[(int)table].Length - start;

    public bool TryRead(ModbusTable table, ushort start, Span<ushort> destination)
    {
        if (!Fits(table, start, destination.Length)) return false;
        lock (_sync) _tables[(int)table].AsSpan(start, destination.Length).CopyTo(destination);
        return true;
    }

    public bool TryWrite(ModbusTable table, ushort start, ReadOnlySpan<ushort> values)
    {
        if (!Fits(table, start, values.Length)) return false;
        if (table is ModbusTable.Coils or ModbusTable.DiscreteInputs)
            foreach (ushort v in values)
                if (v > 1) return false;
        lock (_sync) values.CopyTo(_tables[(int)table].AsSpan(start));
        return true;
    }

    public ModbusSnapshot Snapshot()
    {
        lock (_sync) return new([.. _tables[0]], [.. _tables[1]], [.. _tables[2]], [.. _tables[3]]);
    }
}
