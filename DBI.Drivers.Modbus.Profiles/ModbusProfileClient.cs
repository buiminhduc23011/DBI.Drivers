using System.Buffers.Binary;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;
using DBI.Drivers.Core.Transport;

namespace DBI.Drivers.Modbus.Profiles;

/// <summary>Shared register planning and PDU validation for the TCP and serial adapters.</summary>
public abstract class ModbusProfileClient : WireRegisterClient
{
    readonly byte _unit;
    readonly IModbusProfile _profile;
    readonly ModbusLimits _limits;
    readonly ModbusTCPMessage _message = new();

    private protected ModbusProfileClient(PlcSessionOptions connection, byte unitId, IModbusProfile profile,
        PlcSessionServices? services = null)
        : base(new(ByteOrder.BigEndian, profile?.WordOrder ?? throw new ArgumentNullException(nameof(profile))), connection, services)
    {
        _unit = unitId;
        _profile = profile;
        _limits = profile.Limits ?? throw new ArgumentException("Missing limits.", nameof(profile));
        _limits.Validate();
    }

    protected override RegisterLocation Resolve(PlcTagRequest tag, int units, bool write)
    {
        var point = _profile.Resolve(tag, units, write);
        if (!Enum.IsDefined(point.Area) || point.Address < 0 || point.Address > 65536 - units)
            throw PlcException.Address("Modbus span out of range.");
        bool bits = point.Area is ModbusArea.Coil or ModbusArea.DiscreteInput;
        if (bits != (tag.DataType == PlcDataType.Bool)) throw PlcException.Address("Wrong unit for Modbus area.");
        if (write && point.Area is ModbusArea.DiscreteInput or ModbusArea.InputRegister)
            throw PlcException.Address("Input table is read-only over Modbus.");
        return new(((char)('0' + (byte)point.Area)).ToString() + point.Window, point.Address, bits);
    }

    protected override int MaxRead(RegisterLocation location) => location.Bits ? _limits.ReadBits : _limits.ReadWords;
    protected override int MaxWrite(RegisterLocation location) => location.Bits ? _limits.WriteBits : _limits.WriteWords;

    protected override Task<ushort[]> ReadBlockAsync(RegisterLocation location, int units, CancellationToken ct)
        => Session.ExchangeAsync(false, async io =>
        {
            ushort start = (ushort)location.Start, count = (ushort)units;
            var frame = location.Area[0] switch
            {
                '1' => _message.ReadCoils(_unit, start, count),
                '2' => _message.ReadDiscreteInputs(_unit, start, count),
                '3' => _message.ReadHoldingRegisters(_unit, start, count),
                '4' => _message.ReadInputRegisters(_unit, start, count),
                _ => throw PlcException.Address("Invalid Modbus function.")
            };
            var pdu = await CheckedPduAsync(io, frame).ConfigureAwait(false);
            int expected = location.Bits ? (count + 7) / 8 : count * 2;
            if (pdu.Length != 2 + expected || pdu[1] != expected ||
                location.Bits && count % 8 != 0 && pdu[^1] >> (count % 8) != 0)
                throw PlcException.Frame("Invalid Modbus data length or padding.");
            var values = new ushort[units];
            for (int i = 0; i < units; i++)
                values[i] = location.Bits ? (ushort)((pdu[2 + i / 8] >> (i % 8)) & 1)
                    : BinaryPrimitives.ReadUInt16BigEndian(pdu.AsSpan(2 + i * 2));
            return values;
        }, ct);

    protected override Task WriteBlockAsync(RegisterLocation location, ushort[] values, CancellationToken ct)
        => Session.ExchangeAsync(true, async io =>
        {
            ushort address = (ushort)location.Start;
            var frame = (location.Bits, values.Length) switch
            {
                (true, 1) => _message.WriteSingleCoil(_unit, address, values[0] != 0),
                (true, _) => _message.WriteMultipleCoils(_unit, address, Array.ConvertAll(values, x => x != 0)),
                (false, 1) => _message.WriteSingleRegister(_unit, address, values[0]),
                _ => _message.WriteMultipleRegisters(_unit, address, values)
            };
            var pdu = await CheckedPduAsync(io, frame).ConfigureAwait(false);
            if (!pdu.AsSpan().SequenceEqual(frame.AsSpan(7, 5))) throw PlcException.Frame("Incorrect Modbus write echo.");
            return true;
        }, ct);

    // The existing builder supplies an MBAP prefix and a unit + PDU. Serial takes only the latter.
    private protected abstract Task<byte[]> TransactAsync(WireExchange io, byte[] frame);

    async Task<byte[]> CheckedPduAsync(WireExchange io, byte[] frame)
    {
        var pdu = await TransactAsync(io, frame).ConfigureAwait(false);
        if (pdu.Length == 0) throw PlcException.Frame("Empty Modbus PDU.");
        if (pdu[0] == (frame[7] | 0x80) && pdu.Length == 2 && pdu[1] != 0)
            throw PlcException.Device(pdu[1], "Modbus exception response.");
        if (pdu[0] != frame[7]) throw PlcException.Frame("Invalid Modbus function.");
        return pdu;
    }
}
