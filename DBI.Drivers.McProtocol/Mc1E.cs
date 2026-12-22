using System.Buffers.Binary;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;

namespace DBI.Drivers.McProtocol;

// A-compatible binary 1E subset for FX3U-ENET-ADP, JY997D45801H §§7.3–7.5.
internal static class Mc1E
{
    internal static int Limit(byte code, bool bits, bool write) => code switch
    {
        (byte)'M' or (byte)'X' or (byte)'Y' => bits ? (write ? 160 : 256) : (write ? 10 : 32),
        (byte)'D' or (byte)'R' when !bits => 64,
        _ => throw PlcException.Unsupported("Unknown 1E code or unit.")
    };

    internal static byte[] Request(McDevice device, bool bits, int count, ushort timer, ushort[]? values)
    {
        bool write = values != null;
        if (count < 1 || count > Limit(device.Code, bits, write)) throw PlcException.Capacity("1E point limit exceeded.");
        if (!bits && device.Code is (byte)'M' or (byte)'X' or (byte)'Y' && device.Number % 16 != 0)
            throw PlcException.Address("1E word access to relays requires alignment to 16 points.");
        var frame = new byte[12 + (write ? (bits ? (count + 1) / 2 : count * 2) : 0)];
        frame[0] = (byte)((bits ? 0 : 1) + (write ? 2 : 0));
        frame[1] = 0xff;
        McBinary.Put16(frame, 2, timer);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), device.Number);
        frame[8] = 0x20;
        frame[9] = device.Code;
        frame[10] = (byte)count; // 256 bit points are encoded as 00 00.
        if (values != null) McBinary.PutValues(frame, 12, bits, values);
        return frame;
    }

    internal static async Task<byte[]> RoundTripAsync(WireExchange io, byte[] request, int expected)
    {
        await io.SendAsync(request).ConfigureAwait(false);
        byte[] header = new byte[2];
        await io.ReadExactlyAsync(header).ConfigureAwait(false);
        if (header[0] != request[0] + 0x80) throw PlcException.Frame("1E command mismatch.");
        uint code = header[1];
        if (code != 0)
        {
            if (code == 0x5B)
            {
                var detail = new byte[2];
                await io.ReadExactlyAsync(detail).ConfigureAwait(false);
                if (detail[1] != 0 || detail[0] is < 0x10 or > 0x18) throw PlcException.Frame("Invalid 1E error detail.");
                code = code << 8 | detail[0];
            }
            throw PlcException.Device(code, $"MC 1E completion code 0x{code:X2}.");
        }
        byte[] data = new byte[expected];
        await io.ReadExactlyAsync(data).ConfigureAwait(false);
        return data;
    }
}
