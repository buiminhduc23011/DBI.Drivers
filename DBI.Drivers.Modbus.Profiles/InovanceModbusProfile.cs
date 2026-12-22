using DBI.Drivers.Core;
using static DBI.Drivers.Modbus.Profiles.ModbusArea;

namespace DBI.Drivers.Modbus.Profiles;

public enum InovanceModel { H3U, H5U, Am600Cpu1608Tp, Am610Cpu1608Tp }

/// <summary>Inovance standard Modbus devices. Select the multi-word order explicitly for AM CPUs.</summary>
public sealed class InovanceModbusProfile : IModbusProfile, IModbusTransportProfile
{
    public InovanceModel Model { get; }
    public WordOrder WordOrder { get; }
    public ModbusLimits Limits { get; }
    bool Am => Model is InovanceModel.Am600Cpu1608Tp or InovanceModel.Am610Cpu1608Tp;

    public InovanceModbusProfile(InovanceModel model, WordOrder wordOrder = WordOrder.Device)
    {
        if (!Enum.IsDefined(model)) throw new ArgumentOutOfRangeException(nameof(model));
        Model = model;
        if (!Enum.IsDefined(wordOrder) || Am && wordOrder == WordOrder.Device)
            throw new ArgumentException("Specify the word order used by the AM program.", nameof(wordOrder));
        WordOrder = wordOrder == WordOrder.Device ? WordOrder.LowFirst : wordOrder;
        Limits = model switch
        {
            InovanceModel.H3U => new(255, 123, 255, 120),
            InovanceModel.H5U => new(),
            _ => new(WriteWords: 120)
        };
    }

    void IModbusTransportProfile.ValidateTransport(byte unit, ModbusSerialMode? mode)
    {
        if (!Am) return;
        if (mode == ModbusSerialMode.Ascii) throw new ArgumentException("AM profile supports RTU and TCP.");
        if (unit is 0 or > 247) throw new ArgumentOutOfRangeException(nameof(unit));
    }

    public ModbusPoint Resolve(PlcTagRequest tag, int units, bool write)
    {
        bool bit = tag.DataType == PlcDataType.Bool;
        string name = tag.Address ?? throw PlcException.Address("Missing Inovance device.");
        if (Am && name.StartsWith('%')) name = name[1..];
        var (area, suffix) = DeviceNotation.Split(name);
        if (Am)
        {
            if (area == "MW" && !bit) return new(HoldingRegister, Check(DeviceNotation.Number(suffix), 65536, units), area);
            if (area == "QX" && bit)
            {
                int dot = suffix.IndexOf('.');
                if (dot < 1 || dot != suffix.Length - 2 || suffix[^1] is < '0' or > '7')
                    throw PlcException.Address("Use %QXbyte.bit with bit 0..7.");
                int start = DeviceNotation.Number(suffix.AsSpan(0, dot)) * 8 + (suffix[^1] - '0');
                return new(Coil, Check(start, 8192, units), area);
            }
            throw PlcException.Address("Expected AM %MW or %QX.");
        }

        int i = DeviceNotation.Number(suffix, area is "X" or "Y" ? 8 : 10);
        bool h3 = Model == InovanceModel.H3U;
        ModbusPoint Point(ModbusArea table, int offset, int end, bool readOnly = false, int first = 0)
        {
            if (bit != (table == Coil) || write && readOnly || i < first)
                throw PlcException.Address("Inovance access denied or incorrect unit.");
            return new(table, offset + Check(i, end, units) - first, area + first);
        }
        return area switch
        {
            "X" => Point(Coil, 0xf800, h3 ? 256 : 1024, true),
            "Y" => Point(Coil, 0xfc00, h3 ? 256 : 1024),
            "S" => Point(Coil, 0xe000, 4096),
            "R" => Point(HoldingRegister, 0x3000, 32768),
            "B" when !h3 => Point(Coil, 0x3000, 32768),
            "M" when h3 && i >= 8000 => Point(Coil, 0x1f40, 8512, true, 8000),
            "M" => Point(Coil, 0, h3 ? 7680 : 8000),
            "D" when h3 && i >= 8000 => Point(HoldingRegister, 0x1f40, 8512, true, 8000),
            "D" => Point(HoldingRegister, 0, 8000),
            "SM" when h3 => Point(Coil, 0x2400, 1024, true),
            "SD" when h3 => Point(HoldingRegister, 0x2400, 1024, true),
            "T" when h3 => Point(bit ? Coil : HoldingRegister, 0xf000, 512, true),
            "C" when h3 && bit => Point(Coil, 0xf400, 256, true),
            "C" when h3 && i < 200 => Point(HoldingRegister, 0xf400, 200, true),
            "C" when h3 && !write && tag.DataType is PlcDataType.Int32 or PlcDataType.UInt32 &&
                (units & 1) == 0 && units > 0 && units / 2 <= 256 - i =>
                new(HoldingRegister, 0xf700 + 2 * (i - 200), "C200"),
            _ => throw PlcException.Address("Unknown or unsupported Inovance device.")
        };
    }

    static int Check(int start, int endExclusive, int units) =>
        units > 0 && units <= endExclusive - start ? start : throw PlcException.Address("Inovance span out of range.");
}
