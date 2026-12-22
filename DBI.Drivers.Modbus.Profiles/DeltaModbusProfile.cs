using DBI.Drivers.Core;
using static DBI.Drivers.Modbus.Profiles.ModbusArea;

namespace DBI.Drivers.Modbus.Profiles;

public enum DeltaModel { DvpEh, As228TA, AhCpu500En, AhCpu510En, AhCpu520En, AhCpu530En }

/// <summary>Delta device notation. Select an explicit CPU and independently configure its Modbus connection.</summary>
public sealed class DeltaModbusProfile : IModbusProfile
{
    public DeltaModel Model { get; }
    public WordOrder WordOrder => WordOrder.LowFirst;
    public ModbusLimits Limits { get; }

    public DeltaModbusProfile(DeltaModel model)
    {
        if (!Enum.IsDefined(model)) throw new ArgumentOutOfRangeException(nameof(model));
        Model = model;
        Limits = model == DeltaModel.DvpEh ? new(255, 18, 255, 16) : new();
    }

    public ModbusPoint Resolve(PlcTagRequest tag, int units, bool write)
    {
        var (area, suffix) = DeviceNotation.Split(tag.Address);
        bool bit = tag.DataType == PlcDataType.Bool;
        return Model == DeltaModel.DvpEh
            ? Dvp(area, DeviceNotation.Number(suffix, area is "X" or "Y" ? 8 : 10), bit, units, write)
            : AsOrAh(area, suffix, bit, units, write);
    }

    static ModbusPoint Dvp(string area, int i, bool bit, int units, bool write)
    {
        // The EH table has two disjoint PDU banks in both M and D. M/D 1000..1999 are special devices.
        var map = area switch
        {
            "X" => new Window(DiscreteInput, 0x400, 256, ReadOnly: true),
            "Y" => new Window(Coil, 0x500, 256),
            "S" => new Window(Coil, 0, 1024),
            "M" when i < 1000 => new Window(Coil, 0x800, 1000),
            "M" when i < 1536 => new Window(Coil, 0x800 + 1000, 1536, 1000, true),
            "M" when i < 2000 => new Window(Coil, 0xb000, 2000, 1536, true),
            "M" => new Window(Coil, 0xb000 + 464, 4096, 2000),
            "D" when i < 1000 => new Window(HoldingRegister, 0x1000, 1000),
            "D" when i < 2000 => new Window(HoldingRegister, 0x1000 + 1000, 2000, 1000, true),
            "D" when i < 4096 => new Window(HoldingRegister, 0x1000 + 2000, 4096, 2000),
            "D" => new Window(HoldingRegister, 0x9000, 10000, 4096),
            "T" => new Window(bit ? Coil : HoldingRegister, 0x600, 256, ReadOnly: true),
            "C" => new Window(bit ? Coil : HoldingRegister, 0xe00, bit ? 256 : 200, ReadOnly: true),
            _ => throw PlcException.Address("Unknown DVP-EH device.")
        };
        return map.Resolve(area, i, bit, units, write);
    }

    ModbusPoint AsOrAh(string area, string suffix, bool bit, int units, bool write)
    {
        bool isAs = Model == DeltaModel.As228TA;
        int ioWords = Model switch
        {
            DeltaModel.AhCpu530En => 512, DeltaModel.AhCpu520En => 256, DeltaModel.AhCpu510En => 128, _ => 64
        };
        int dWords = isAs ? 30000 : Model == DeltaModel.AhCpu500En ? 16384 : 32768;
        int i = bit && area is "X" or "Y" ? DeviceNotation.WordBit(suffix) : DeviceNotation.Number(suffix);
        var map = area switch
        {
            "X" when bit => new Window(DiscreteInput, 0x6000, ioWords * 16, ReadOnly: true),
            "Y" when bit => new Window(Coil, 0xa000, ioWords * 16),
            "X" => new Window(InputRegister, 0x8000, ioWords, ReadOnly: true),
            "Y" => new Window(HoldingRegister, 0xa000, ioWords),
            "M" => new Window(Coil, 0, 8192),
            "D" => new Window(HoldingRegister, 0, dWords),
            "S" => new Window(Coil, 0x5000, 2048),
            "SM" => new Window(Coil, 0x4000, isAs ? 4096 : 2048, ReadOnly: true),
            "SR" => new Window(HoldingRegister, 0xc000, 2048, ReadOnly: true),
            "E" => new Window(HoldingRegister, 0xfe00, isAs ? 10 : 32, ReadOnly: true),
            "T" => new Window(bit ? Coil : HoldingRegister, 0xe000, isAs ? 512 : 2048, ReadOnly: true),
            "C" => new Window(bit ? Coil : HoldingRegister, 0xf000, isAs ? 512 : 2048, ReadOnly: true),
            "HC" when bit => new Window(Coil, 0xfc00, isAs ? 256 : 64, ReadOnly: true),
            _ => throw PlcException.Address("Unknown or unsupported AS/AH device.")
        };
        return map.Resolve(area, i, bit, units, write);
    }

    readonly record struct Window(ModbusArea Table, int Offset, int EndExclusive, int First = 0, bool ReadOnly = false)
    {
        public ModbusPoint Resolve(string name, int i, bool bit, int units, bool write)
        {
            if (units < 1 || i < First || units > EndExclusive - i ||
                bit != (Table is Coil or DiscreteInput) || write && ReadOnly)
                throw PlcException.Address("Delta span, unit or permission is invalid.");
            return new(Table, Offset + (i - First), name + First);
        }
    }
}
