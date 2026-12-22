using DBI.Drivers.Core;

namespace DBI.Drivers.Modbus.Profiles;

public enum SchneiderCpu { Tm221Ce24R, Tm241Ce24R, Tm251Mese, Tm262L01Mese8T }

/// <summary>Regular Modbus server on the selected Modicon CPU. No relocation or network I/O tables.</summary>
public sealed class SchneiderModbusProfile : IModbusProfile, IModbusTransportProfile
{
    public SchneiderCpu Cpu { get; }
    public WordOrder WordOrder { get; }
    public int MemoryBitCount { get; }
    public ModbusLimits Limits { get; }
    bool M221 => Cpu == SchneiderCpu.Tm221Ce24R;

    public SchneiderModbusProfile(SchneiderCpu cpu, WordOrder wordOrder = WordOrder.Device, bool m221BeforeV13 = false)
    {
        if (!Enum.IsDefined(cpu)) throw new ArgumentOutOfRangeException(nameof(cpu));
        Cpu = cpu;
        if (!Enum.IsDefined(wordOrder) || !M221 && wordOrder == WordOrder.Device)
            throw new ArgumentException("Specify the word order used by the controller program.", nameof(wordOrder));
        if (m221BeforeV13 && !M221)
            throw new ArgumentException("The compatibility option only applies to M221.", nameof(m221BeforeV13));
        WordOrder = wordOrder == WordOrder.Device ? WordOrder.LowFirst : wordOrder;
        MemoryBitCount = M221 ? m221BeforeV13 ? 512 : 1024 : 0;
        Limits = M221 ? new(ReadBits: 128, WriteBits: 128) : new();
    }

    void IModbusTransportProfile.ValidateTransport(byte unit, ModbusSerialMode? mode)
    {
        if (mode == null && unit != 255)
            throw new ArgumentException("Use Unit ID 255 for the embedded Modbus TCP server.", nameof(unit));
    }

    public ModbusPoint Resolve(PlcTagRequest tag, int units, bool write)
    {
        if (string.IsNullOrEmpty(tag.Address)) throw PlcException.Address("Missing Modicon address.");
        var text = tag.Address.AsSpan();
        bool coil;
        int start;
        if (text.StartsWith("%MW", StringComparison.OrdinalIgnoreCase))
        {
            coil = false;
            start = DeviceNotation.Number(text[3..]);
        }
        else if (text.StartsWith("%M", StringComparison.OrdinalIgnoreCase))
        {
            coil = true;
            start = DeviceNotation.Number(text[2..]);
        }
        else if (text.Length is 5 or 6 && text[0] is '0' or '4')
        {
            // The table digit is not part of the PDU offset. 40001 and 400001 are both %MW0.
            coil = text[0] == '0';
            start = DeviceNotation.Number(text[1..]) - 1;
        }
        else throw PlcException.Address("Expected %MW, %M or a 5/6-digit 0x or 4x Modicon reference.");

        if (start < 0 || units <= 0 || coil != (tag.DataType == PlcDataType.Bool))
            throw PlcException.Address("Invalid Modicon unit or reference number.");
        if (coil)
        {
            if (!M221 || units > MemoryBitCount - start)
                throw PlcException.Address("Unavailable or out-of-bounds Modicon memory bit.");
            return new(ModbusArea.Coil, start, "M");
        }
        if (M221 && units <= 8000 - start || !M221 && units <= 60000 - start)
            return new(ModbusArea.HoldingRegister, start, "MW");
        if (!M221 && !write && start >= 60000 && units <= 60200 - start)
            return new(ModbusArea.HoldingRegister, start, "Diagnostics");
        throw PlcException.Address("Outside the Modicon memory window or read-only diagnostic area.");
    }
}
