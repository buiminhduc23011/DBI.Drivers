using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;
using static System.Buffers.Binary.BinaryPrimitives;

namespace DBI.Drivers.EtherNetIP;

internal static class Encapsulation
{
    public const ushort Register = 0x65, Unregister = 0x66, SendRRData = 0x6f;
    const int Header = 24, CpfPrefix = 16;

    public static byte[] Frame(ushort command, uint handle, ulong context, ReadOnlySpan<byte> payload)
    {
        var frame = new byte[Header + payload.Length];
        WriteUInt16LittleEndian(frame, command);
        WriteUInt16LittleEndian(frame.AsSpan(2), checked((ushort)payload.Length));
        WriteUInt32LittleEndian(frame.AsSpan(4), handle);
        WriteUInt64LittleEndian(frame.AsSpan(12), context);
        payload.CopyTo(frame.AsSpan(Header));
        return frame;
    }

    public static async Task<(uint Handle, byte[] Payload)> ReceiveAsync(WireExchange io, ushort command,
        uint handle, ulong context, int maxCipBytes)
    {
        var header = new byte[Header];
        await io.ReadExactlyAsync(header).ConfigureAwait(false);
        if (ReadUInt16LittleEndian(header) != command || ReadUInt64LittleEndian(header.AsSpan(12)) != context ||
            ReadUInt32LittleEndian(header.AsSpan(20)) != 0)
            throw PlcException.Frame("Invalid encapsulation command, context or options.");
        uint status = ReadUInt32LittleEndian(header.AsSpan(8));
        if (status != 0)
            throw new PlcException(new(status == 0x64 ? PlcErrorKind.Disconnected : PlcErrorKind.Frame,
                $"Encapsulation status 0x{status:X8}.", status));
        uint received = ReadUInt32LittleEndian(header.AsSpan(4));
        if (received == 0 || command != Register && received != handle)
            throw PlcException.Frame("Wrong encapsulation session.");
        int length = ReadUInt16LittleEndian(header.AsSpan(2));
        if (command == Register ? length != 4 : length < CpfPrefix + 4 || length > CpfPrefix + maxCipBytes)
            throw PlcException.Frame("Invalid encapsulation length.");
        var payload = new byte[length];
        await io.ReadExactlyAsync(payload).ConfigureAwait(false);
        return (received, payload);
    }

    public static byte[] Pack(byte[] request, byte? slot)
    {
        byte[] message = request;
        if (slot.HasValue)
        {
            int padded = request.Length + (request.Length & 1);
            // Connection Manager class 6, instance 1. The embedded size excludes its optional pad.
            message = new byte[10 + padded + 4];
            new byte[] { 0x52, 2, 0x20, 6, 0x24, 1, 0x0a, 0x0c }.CopyTo(message, 0);
            WriteUInt16LittleEndian(message.AsSpan(8), (ushort)request.Length);
            request.CopyTo(message, 10);
            message[^4] = 1; // route path size in words
            message[^2] = 1; // backplane port
            message[^1] = slot.Value;
        }
        var cpf = new byte[CpfPrefix + message.Length];
        cpf[6] = 2; // null address item then Unconnected Data Item
        cpf[12] = 0xb2;
        WriteUInt16LittleEndian(cpf.AsSpan(14), (ushort)message.Length);
        message.CopyTo(cpf, CpfPrefix);
        return cpf;
    }

    public static CipResponse Unpack(ReadOnlySpan<byte> cpf, byte service, bool routed)
    {
        if (ReadUInt32LittleEndian(cpf) != 0 || ReadUInt16LittleEndian(cpf[6..]) != 2 ||
            ReadUInt32LittleEndian(cpf[8..]) != 0 || ReadUInt16LittleEndian(cpf[12..]) != 0xb2 ||
            ReadUInt16LittleEndian(cpf[14..]) != cpf.Length - CpfPrefix)
            throw PlcException.Frame("Invalid unconnected CPF items or length.");
        return CipResponse.Parse(cpf[CpfPrefix..], service, routed);
    }
}
