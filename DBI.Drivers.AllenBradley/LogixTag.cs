using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;
using DBI.Drivers.EtherNetIP;
using static System.Buffers.Binary.BinaryPrimitives;

namespace DBI.Drivers.AllenBradley;

internal sealed class LogixTag
{
    static readonly RegisterCodec Codec = new(ByteOrder.LittleEndian, WordOrder.LowFirst);
    internal PlcTagRequest Tag { get; }
    internal CipPath Path { get; }
    internal ushort Type { get; }
    internal ushort Handle { get; }
    internal int Width { get; }
    internal int TypeBytes => Type == 0x2a0 ? 4 : 2;
    internal int Size => Width * Tag.Count;
    internal int ReadSize => Path.ByteCount + 4;
    internal int ReplySize => 4 + TypeBytes + Size;
    internal int WriteSize => ReadSize + TypeBytes + Size;

    internal LogixTag(PlcTagRequest tag, bool programTags, IReadOnlyDictionary<string, ushort> handles)
    {
        if (string.IsNullOrWhiteSpace(tag.Id) || tag.Id.Length > 256) throw PlcException.Address("Invalid ID.");
        Tag = tag;
        Path = LogixAddress.Parse(tag.Address, programTags);
        if (tag.Count is < 1 or > 65535) throw PlcException.Capacity("Invalid Logix element count.");
        if (tag.ByteOrder is not (ByteOrder.Device or ByteOrder.LittleEndian) ||
            tag.WordOrder is not (WordOrder.Device or WordOrder.LowFirst) ||
            tag.Text != null && (tag.DataType != PlcDataType.String || tag.Text.Encoding != PlcEncoding.Ascii))
            throw PlcException.Conversion("Logix typed values are little-endian. STRING uses LEN and ASCII.");

        (int type, int width) = tag.DataType switch
        {
            PlcDataType.Bool when tag.Count == 1 && !tag.Address.EndsWith(']') => (0xc1, 1),
            PlcDataType.Bool => throw PlcException.Unsupported("Packed BOOL arrays are not scalar BOOL tags."),
            PlcDataType.Bytes => (0xc2, 1),
            PlcDataType.Int16 => (0xc3, 2),
            PlcDataType.Int32 => (0xc4, 4),
            PlcDataType.Int64 => (0xc5, 8),
            PlcDataType.Float32 => (0xca, 4),
            PlcDataType.UInt32 => (0xd3, 4), // DWORD
            PlcDataType.String when tag.Count == 1 => (0x2a0, 88),
            _ => throw PlcException.Unsupported("Unsupported Logix type or array.")
        };
        Type = (ushort)type;
        Width = width;
        if (Size > 65536) throw PlcException.Capacity("Logix payload exceeds 64 KiB.");
        if (Type == 0x2a0)
        {
            if (!handles.TryGetValue(tag.Address, out ushort handle))
                throw PlcException.Unsupported("Declare a verified STRING template handle for this tag.");
            Handle = handle;
        }
    }

    internal byte[] ReadRequest(int max, int? offset = null)
    {
        var args = new byte[offset.HasValue ? 6 : 2];
        WriteUInt16LittleEndian(args, (ushort)Tag.Count);
        if (offset.HasValue) WriteInt32LittleEndian(args.AsSpan(2), offset.Value);
        return new CipRequest(offset.HasValue ? (byte)0x52 : (byte)0x4c, Path, args).Encode(max);
    }

    internal byte[] WriteRequest(int max, ReadOnlySpan<byte> bytes, int? offset = null)
    {
        int header = TypeBytes + (offset.HasValue ? 6 : 2);
        var data = new byte[header + bytes.Length];
        WriteUInt16LittleEndian(data, Type);
        if (TypeBytes == 4) WriteUInt16LittleEndian(data.AsSpan(2), Handle);
        WriteUInt16LittleEndian(data.AsSpan(TypeBytes), (ushort)Tag.Count);
        if (offset.HasValue) WriteInt32LittleEndian(data.AsSpan(TypeBytes + 2), offset.Value);
        bytes.CopyTo(data.AsSpan(header));
        return new CipRequest(offset.HasValue ? (byte)0x53 : (byte)0x4d, Path, data).Encode(max);
    }

    internal ReadOnlyMemory<byte> CheckType(ReadOnlyMemory<byte> response)
    {
        if (response.Length < 2) throw PlcException.Frame("Missing Logix type.");
        ushort actual = ReadUInt16LittleEndian(response.Span);
        if (actual != Type) throw PlcException.Conversion($"Expected Logix type 0x{Type:X4}, received 0x{actual:X4}.");
        if (response.Length < TypeBytes) throw PlcException.Frame("Incomplete Logix type.");
        if (TypeBytes == 4 && ReadUInt16LittleEndian(response.Span[2..]) != Handle)
            throw PlcException.Conversion("STRING template handle mismatch.");
        return response[TypeBytes..];
    }

    internal byte[] Encode(object? value)
    {
        if (value?.GetType() != RegisterCodec.ValueType(Tag)) throw PlcException.Conversion("Value does not match Logix tag.");
        switch (value)
        {
            case bool flag: return [flag ? (byte)0xff : (byte)0];
            case byte[] bytes when bytes.Length == Size: return (byte[])bytes.Clone();
            case byte[]: throw PlcException.Conversion("SINT payload length mismatch.");
            case string text:
                if (text.Length > 82 || text.Any(c => !char.IsAscii(c))) throw PlcException.Conversion("STRING must fit 82 ASCII bytes.");
                var field = new byte[88];
                WriteInt32LittleEndian(field, text.Length);
                Encoding.ASCII.GetBytes(text, field.AsSpan(4));
                return field;
        }
        var words = Codec.Encode(Tag, value);
        var result = new byte[Size];
        for (int i = 0; i < words.Length; i++) WriteUInt16LittleEndian(result.AsSpan(2 * i), words[i]);
        return result;
    }

    internal object Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != Size) throw PlcException.Frame("Wrong Logix data length.");
        if (Type == 0xc1)
            return bytes[0] switch { 0 => false, 255 => true, _ => throw PlcException.Frame("Invalid BOOL byte.") };
        if (Type == 0xc2) return bytes.ToArray();
        if (Type == 0x2a0)
        {
            int len = ReadInt32LittleEndian(bytes);
            if (len is < 0 or > 82 || bytes.Slice(4, len).ContainsAnyExceptInRange((byte)0, (byte)127))
                throw PlcException.Conversion("Invalid STRING length or ASCII data.");
            return Encoding.ASCII.GetString(bytes.Slice(4, len));
        }
        var words = new ushort[Size / 2];
        for (int i = 0; i < words.Length; i++) words[i] = ReadUInt16LittleEndian(bytes[(2 * i)..]);
        return Codec.Decode(Tag, words);
    }
}
