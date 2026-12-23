using DBI.Drivers.Core;
using static DBI.Drivers.Modbus.Profiles.ModbusArea;

namespace DBI.Drivers.Modbus.Profiles;

public enum XinjeModel { XD3, XD5, XD3E, XD5E }

/// <summary>Xinje XD Modbus slave mapping. X/Y use octal indices and FC01, including inputs.</summary>
public sealed class XinjeModbusProfile : IModbusProfile, IModbusTransportProfile
{
    public XinjeModel Model { get; }
    public WordOrder WordOrder => WordOrder.LowFirst;
    int IModbusTransportProfile.MinimumRtuGapMs => 10; // XD/XL Instruction manual §6-2-4

    public XinjeModbusProfile(XinjeModel model)
    {
        if (!Enum.IsDefined(model)) throw new ArgumentOutOfRangeException(nameof(model));
        Model = model;
    }

    void IModbusTransportProfile.ValidateTransport(byte unit, ModbusSerialMode? mode)
    {
        if (mode is null && Model is XinjeModel.XD3 or XinjeModel.XD5)
            throw new ArgumentException("Use RTU or ASCII for XD3/XD5. TCP requires XD3E/XD5E.");
        if (unit is 0 or > 247) throw new ArgumentOutOfRangeException(nameof(unit));
    }

    public ModbusPoint Resolve(PlcTagRequest tag, int units, bool write)
    {
        var (area, suffix) = DeviceNotation.Split(tag.Address);
        int i = DeviceNotation.Number(suffix, area is "X" or "Y" ? 8 : 10);
        bool small = Model is XinjeModel.XD3 or XinjeModel.XD3E;
        int memory = small ? 8000 : 20480;
        int timers = small ? 576 : 4096;
        int system = small ? 2048 : 4096;
        DeviceWindow map = area switch
        {
            "X" or "Y" => IoWindow(i, area == "X", true, small),
            "ID" or "QD" => IoWindow(i, area == "ID", false, small),
            "M" => new(Coil, 0, memory),
            "S" => new(Coil, 0x7000, small ? 1024 : 8000),
            "SM" => new(Coil, 0x9000, system, ReadOnly: true),
            "T" => new(Coil, 0xa000, timers, ReadOnly: true),
            "C" => new(Coil, 0xb000, timers, ReadOnly: true),
            "HM" => new(Coil, 0xc100, small ? 960 : 6144),
            "D" => new(HoldingRegister, 0, memory),
            "SD" => new(HoldingRegister, 0x7000, system, ReadOnly: true),
            "TD" => new(HoldingRegister, 0x8000, timers, ReadOnly: true),
            "CD" => new(HoldingRegister, 0x9000, timers, ReadOnly: true),
            "HD" => new(HoldingRegister, 0xa080, small ? 1000 : 6144),
            "HSD" => new(HoldingRegister, 0xb880, small ? 500 : 1024, ReadOnly: true),
            "FD" => new(HoldingRegister, 0xc4c0, small ? 5120 : 8192, ReadOnly: true),
            _ => throw PlcException.Address("Unknown or unsupported Xinje XD device.")
        };
        return map.Resolve(area, i, tag.DataType == PlcDataType.Bool, units, write);
    }

    static DeviceWindow IoWindow(int index, bool input, bool bit, bool small)
    {
        var table = bit ? Coil : HoldingRegister;
        int offset = input ? 0x5000 : 0x6000;
        int size = bit ? 64 : 100;
        // Module 1 starts at X10000 (octal) or ID10000 (decimal), 0x100 after the CPU.
        int start = bit ? 4096 : 10000;
        if (index < start) return new(table, offset, size, ReadOnly: input);
        int module = (index - start) / size;
        if (module >= (small ? 10 : 16)) throw PlcException.Address("Unsupported Xinje extension module.");
        int first = start + module * size;
        return new(table, offset + 0x100 + module * size, first + size, first, input);
    }
}
