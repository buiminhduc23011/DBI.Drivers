using DBI.Drivers.Core;
using static DBI.Drivers.Modbus.Profiles.ModbusArea;

namespace DBI.Drivers.Modbus.Profiles;

public enum SamkoonModel { FGs16MR, FGs16MT, FGs32MT, FAs32MtAcE }

/// <summary>Samkoon PLC V1.0.0, tables 1.1.1 and 14.1.2. Offsets are decimal PDU addresses.</summary>
public sealed class SamkoonModbusProfile : IModbusProfile, IModbusTransportProfile
{
    public SamkoonModel Model { get; }
    public WordOrder WordOrder => WordOrder.LowFirst;

    public SamkoonModbusProfile(SamkoonModel model)
    {
        if (!Enum.IsDefined(model)) throw new ArgumentOutOfRangeException(nameof(model));
        Model = model;
    }

    void IModbusTransportProfile.ValidateTransport(byte unit, ModbusSerialMode? mode)
    {
        if (mode == ModbusSerialMode.Ascii || mode is null && Model != SamkoonModel.FAs32MtAcE)
            throw new ArgumentException("Use RTU for FGs or RTU/TCP for FAs-32MT-AC-E.");
        if (unit is 0 or > 127) throw new ArgumentOutOfRangeException(nameof(unit));
    }

    public ModbusPoint Resolve(PlcTagRequest tag, int units, bool write)
    {
        var (area, suffix) = DeviceNotation.Split(tag.Address);
        int i = DeviceNotation.Number(suffix, area is "X" or "Y" ? 8 : 10);
        int io = Model is SamkoonModel.FGs16MR or SamkoonModel.FGs16MT ? 64 : 128;
        if (area == "CV" && i >= 200)
        {
            // CV200 occupies 61024 (low) and 61025 (high). Each subsequent counter advances two words.
            if (write || tag.DataType is not (PlcDataType.Int32 or PlcDataType.UInt32) ||
                units < 2 || units % 2 != 0 || units / 2 > 256 - i)
                throw PlcException.Address("CV200..CV255 require a read of whole 32-bit counters.");
            return new(HoldingRegister, 61024 + 2 * (i - 200), "CV200");
        }

        DeviceWindow map = area switch
        {
            "X" => new(DiscreteInput, 0, io, ReadOnly: true),
            "Y" => new(Coil, 10000, io),
            "M" when i < 8000 => new(Coil, 30000, 8000),
            "M" => new(Coil, 38000, 8192, 8000, true),
            "S" => new(Coil, 50000, 1000),
            "C" => new(Coil, 60512, 256, ReadOnly: true),
            "T" => new(Coil, 60768, 256, ReadOnly: true),
            "AI" => new(HoldingRegister, 20000, 32, ReadOnly: true),
            "AO" => new(HoldingRegister, 20512, 32),
            "D" when i < 8000 => new(HoldingRegister, 40000, 8000),
            "D" => new(HoldingRegister, 48000, 8192, 8000, true),
            "CV" => new(HoldingRegister, 60000, 200, ReadOnly: true),
            "TV" => new(HoldingRegister, 60256, 256, ReadOnly: true),
            _ => throw PlcException.Address("Unknown or unsupported Samkoon device.")
        };
        return map.Resolve(area, i, tag.DataType == PlcDataType.Bool, units, write);
    }
}
