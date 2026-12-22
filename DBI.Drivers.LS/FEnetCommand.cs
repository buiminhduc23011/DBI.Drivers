using System.Text;
using DBI.Drivers.Core;
using static System.Buffers.Binary.BinaryPrimitives;

namespace DBI.Drivers.LS;

internal sealed record FEnetCommand(ushort Type, string[] Names, int Width, byte[]? Data)
{
    public bool Write => Data is not null;
    public int MaxResponse => Write ? 10 : 10 + (Width + 2) * Names.Length;

    public byte[] Encode()
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write((ushort)(Write ? 0x58 : 0x54));
        writer.Write(Type);
        writer.Write((ushort)0);
        writer.Write((ushort)Names.Length);
        foreach (string name in Names)
        {
            writer.Write((ushort)name.Length);
            writer.Write(Encoding.ASCII.GetBytes(name));
        }
        if (Data != null)
        {
            for (int i = 0; i < Names.Length; i++)
            {
                writer.Write((ushort)Width);
                writer.Write(Data, i * Width, Width);
            }
        }
        else if (Type == 0x14) writer.Write((ushort)Width);
        return buffer.ToArray();
    }

    public byte[] Parse(ReadOnlySpan<byte> body)
    {
        if (body.Length < 9 || ReadUInt16LittleEndian(body) != (Write ? 0x59 : 0x55) ||
            ReadUInt16LittleEndian(body[2..]) != Type)
            throw PlcException.Frame("Wrong XGT command or type.");
        // Bytes 4 and 5 are reserved. The manual's server example has nonzero bytes here.
        if (ReadUInt16LittleEndian(body[6..]) != 0)
        {
            if (body.Length > 10) throw PlcException.Frame("Extra data after XGT error.");
            throw PlcException.Device(body[8], "XGT server rejected the command.");
        }
        if (body.Length != MaxResponse || ReadUInt16LittleEndian(body[8..]) != Names.Length)
            throw PlcException.Frame("Invalid XGT acknowledgement or block count.");
        if (Write) return [];

        var result = new byte[Names.Length * Width];
        var remaining = body[10..];
        for (int i = 0; i < Names.Length; i++)
        {
            if (ReadUInt16LittleEndian(remaining) != Width || Type == 0 && remaining[2] > 1)
                throw PlcException.Frame("Invalid XGT data length or bit.");
            remaining.Slice(2, Width).CopyTo(result.AsSpan(i * Width));
            remaining = remaining[(2 + Width)..];
        }
        return result;
    }
}
