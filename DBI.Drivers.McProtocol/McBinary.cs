using System.Buffers.Binary;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;

namespace DBI.Drivers.McProtocol;

internal static class McBinary
{
    internal static void Put16(byte[] data, int offset, ushort value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), value);

    internal static ushort Get16(byte[] data, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset));

    internal static void PutDevice(byte[] data, int offset, McDevice device)
    {
        data[offset] = (byte)device.Number;
        data[offset + 1] = (byte)(device.Number >> 8);
        data[offset + 2] = (byte)(device.Number >> 16);
        data[offset + 3] = device.Code;
    }

    internal static void PutValues(byte[] data, int offset, bool bits, ushort[] values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            if (!bits) Put16(data, offset + 2 * i, values[i]);
            else
            {
                if (values[i] > 1) throw PlcException.Conversion("Expected bit state 0 or 1.");
                data[offset + i / 2] |= (byte)(values[i] << (i % 2 == 0 ? 4 : 0));
            }
        }
    }

    internal static byte[] Request(McOptions options, ushort command, ushort subcommand, ReadOnlySpan<byte> payload)
    {
        var frame = new byte[15 + payload.Length];
        frame[0] = 0x50;
        frame[2] = options.Route.Network;
        frame[3] = options.Route.Pc;
        Put16(frame, 4, options.Route.ModuleIo);
        frame[6] = options.Route.Station;
        Put16(frame, 7, checked((ushort)(frame.Length - 9)));
        Put16(frame, 9, options.MonitoringTimer);
        Put16(frame, 11, command);
        Put16(frame, 13, subcommand);
        payload.CopyTo(frame.AsSpan(15));
        return frame;
    }

    internal static async Task<byte[]> RoundTripAsync(WireExchange io, byte[] request, int expected, bool fourE, bool udp)
    {
        byte[] header = new byte[11];
        byte[]? packet = null;
        if (udp)
        {
            await io.SendAsync(request).ConfigureAwait(false);
            packet = new byte[header.Length + Math.Max(expected, 9) + 1];
            int lengthReceived = await io.ReceiveAsync(packet).ConfigureAwait(false);
            if (lengthReceived < header.Length || Get16(packet, 7) + 9 != lengthReceived)
                throw PlcException.Frame("Truncated or surplus MC datagram data.");
            Array.Copy(packet, header, header.Length);
        }
        else if (fourE)
        {
            // The remainder starting at the network byte is identical to the 3E envelope.
            ushort serial = unchecked((ushort)io.RequestId);
            byte[] frame = [0x54, 0, (byte)serial, (byte)(serial >> 8), 0, 0, .. request.AsSpan(2)];
            await io.SendAsync(frame).ConfigureAwait(false);
            var prefix = new byte[6];
            await io.ReadExactlyAsync(prefix).ConfigureAwait(false);
            if (Get16(prefix, 0) != 0xd4 || Get16(prefix, 2) != serial || Get16(prefix, 4) != 0)
                throw PlcException.Frame("Invalid MC 4E serial or reserved bytes.");
            header[0] = 0xd0;
            await io.ReadExactlyAsync(header.AsMemory(2)).ConfigureAwait(false);
        }
        else
        {
            await io.SendAsync(request).ConfigureAwait(false);
            await io.ReadExactlyAsync(header).ConfigureAwait(false);
        }
        if (header[0] != 0xd0 || header[1] != 0 || !header.AsSpan(2, 5).SequenceEqual(request.AsSpan(2, 5)))
            throw PlcException.Frame("Wrong MC response subheader or route.");
        int length = Get16(header, 7);
        ushort code = Get16(header, 9);
        if (code != 0)
        {
            if (length == 11)
            {
                var detail = new byte[9];
                if (packet == null) await io.ReadExactlyAsync(detail).ConfigureAwait(false);
                else Array.Copy(packet, header.Length, detail, 0, detail.Length);
                if (!detail.AsSpan(0, 5).SequenceEqual(request.AsSpan(2, 5)) ||
                    !detail.AsSpan(5, 4).SequenceEqual(request.AsSpan(11, 4)))
                    throw PlcException.Frame("MC error route or command mismatch.");
            }
            else if (length != 2) throw PlcException.Frame("Invalid MC error length.");
            throw PlcException.Device(code, $"MC end code 0x{code:X4}.");
        }
        if (length != expected + 2) throw PlcException.Frame("Invalid MC response length.");
        byte[] data = new byte[expected];
        if (packet == null) await io.ReadExactlyAsync(data).ConfigureAwait(false);
        else Array.Copy(packet, header.Length, data, 0, expected);
        return data;
    }

    internal static ushort[] Decode(byte[] data, bool bits, int units)
    {
        var values = new ushort[units];
        if (bits && (units & 1) != 0 && (data[^1] & 15) != 0)
            throw PlcException.Frame("Nonzero MC bit padding.");
        for (int i = 0; i < units; i++)
        {
            if (!bits) values[i] = Get16(data, 2 * i);
            else
            {
                int value = (data[i / 2] >> (i % 2 == 0 ? 4 : 0)) & 15;
                if (value > 1) throw PlcException.Frame("Invalid MC bit nibble.");
                values[i] = (ushort)value;
            }
        }
        return values;
    }
}
