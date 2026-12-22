using DBI.Drivers.Core;
using static System.Buffers.Binary.BinaryPrimitives;

namespace DBI.Drivers.LS;

internal static class FEnetFrame
{
    static ReadOnlySpan<byte> Company => "LSIS-XGT\0\0"u8;

    static byte Checksum(ReadOnlySpan<byte> header, FEnetChecksum mode)
    {
        if (mode == FEnetChecksum.ReservedZero) return 0;
        int sum = 0;
        foreach (byte b in header[..19]) sum += b;
        return (byte)(sum & 255);
    }

    public static byte[] Request(byte cpu, ushort invoke, FEnetChecksum mode, byte[] body)
    {
        var frame = new byte[20 + body.Length];
        Company.CopyTo(frame);
        frame[12] = cpu;
        frame[13] = 0x33;
        WriteUInt16LittleEndian(frame.AsSpan(14), invoke);
        WriteUInt16LittleEndian(frame.AsSpan(16), checked((ushort)body.Length));
        frame[19] = Checksum(frame, mode);
        body.CopyTo(frame, 20);
        return frame;
    }

    public static int Validate(ReadOnlySpan<byte> header, byte cpu, ushort invoke, FEnetOptions options, int max)
    {
        if (!header[..10].SequenceEqual(Company) || header[12] != cpu || header[13] != 0x11 ||
            ReadUInt16LittleEndian(header[14..]) != invoke || header[19] != Checksum(header, options.Checksum) ||
            options.ExpectedModuleLocation is byte expected && header[18] != expected)
            throw PlcException.Frame("Unmatched XGT response header.");
        int length = ReadUInt16LittleEndian(header[16..]);
        if (length < 9 || length > max) throw PlcException.Frame("Invalid XGT response size.");
        return length;
    }
}
