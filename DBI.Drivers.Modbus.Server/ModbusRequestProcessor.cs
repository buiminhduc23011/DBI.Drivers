using System.Buffers.Binary;

namespace DBI.Drivers.Modbus.Server;

/// <summary>Stateless request PDU processor for FC01..06, 15 and 16. No MBAP header, unit ID or CRC.</summary>
public sealed class ModbusRequestProcessor(IModbusStore store)
{
    readonly IModbusStore _store = store ?? throw new ArgumentNullException(nameof(store));

    public byte[] Process(ReadOnlySpan<byte> request)
    {
        if (request.Length is < 1 or > 253) throw new ArgumentOutOfRangeException(nameof(request));
        byte fc = request[0];
        if (fc is not (>= 1 and <= 6 or 15 or 16)) return ExceptionPdu(fc, 1);
        if (request.Length < 5 || fc <= 6 && request.Length != 5) return ExceptionPdu(fc, 3);
        ushort start = BinaryPrimitives.ReadUInt16BigEndian(request[1..]);
        ushort argument = BinaryPrimitives.ReadUInt16BigEndian(request[3..]);
        try
        {
            return fc switch
            {
                <= 4 => Read(fc, start, argument),
                <= 6 => WriteSingle(request, fc, start, argument),
                _ => WriteMultiple(request, fc, start, argument)
            };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A failing store is a device failure. Do not leak exception details on the wire.
            return ExceptionPdu(fc, 4);
        }
    }

    static byte[] ExceptionPdu(byte function, byte code) => [(byte)(function | 0x80), code];

    byte[] Read(byte fc, ushort start, ushort count)
    {
        bool bits = fc < 3;
        if (count == 0 || count > (bits ? 2000 : 125)) return ExceptionPdu(fc, 3);
        var values = new ushort[count];
        if (start + count > 65536 || !_store.TryRead((ModbusTable)(fc - 1), start, values)) return ExceptionPdu(fc, 2);
        int length = bits ? (count + 7) / 8 : count * 2;
        var response = new byte[2 + length];
        response[0] = fc;
        response[1] = (byte)length;
        for (int i = 0; i < values.Length; i++)
        {
            if (bits)
            {
                if (values[i] > 1) return ExceptionPdu(fc, 4);
                response[2 + i / 8] |= (byte)(values[i] << (i % 8));
            }
            else BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(2 + i * 2), values[i]);
        }
        return response;
    }

    byte[] WriteSingle(ReadOnlySpan<byte> request, byte fc, ushort start, ushort value)
    {
        bool bit = fc == 5;
        if (bit && value is not (0 or 0xff00)) return ExceptionPdu(fc, 3);
        var table = bit ? ModbusTable.Coils : ModbusTable.HoldingRegisters;
        return _store.TryWrite(table, start, [bit ? (ushort)(value >> 15) : value])
            ? request.ToArray() : ExceptionPdu(fc, 2);
    }

    byte[] WriteMultiple(ReadOnlySpan<byte> request, byte fc, ushort start, ushort count)
    {
        bool bits = fc == 15;
        if (count == 0 || count > (bits ? 1968 : 123)) return ExceptionPdu(fc, 3);
        int bytes = bits ? (count + 7) / 8 : count * 2;
        if (request.Length != bytes + 6 || request[5] != bytes ||
            bits && count % 8 != 0 && request[^1] >> (count % 8) != 0)
            return ExceptionPdu(fc, 3);
        if (start + count > 65536) return ExceptionPdu(fc, 2);
        var values = new ushort[count];
        for (int i = 0; i < count; i++)
            values[i] = bits ? (ushort)((request[6 + i / 8] >> (i % 8)) & 1)
                : BinaryPrimitives.ReadUInt16BigEndian(request[(6 + i * 2)..]);
        var table = bits ? ModbusTable.Coils : ModbusTable.HoldingRegisters;
        return _store.TryWrite(table, start, values) ? request[..5].ToArray() : ExceptionPdu(fc, 2);
    }
}
