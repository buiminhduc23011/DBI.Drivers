using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;
using TwinCAT.Ads;
using TwinCAT.Ads.TypeSystem;

namespace DBI.Drivers.Beckhoff;

internal sealed partial class AdsTag
{
    static readonly RegisterCodec Codec = new(ByteOrder.LittleEndian, WordOrder.LowFirst);
    static readonly Encoding Ascii = Encoding.GetEncoding("us-ascii", EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    public PlcTagRequest Tag { get; }
    public int Size { get; }
    readonly AdsDataTypeId _type;
    Encoding Text => Tag.Text?.Encoding == PlcEncoding.Utf8 ? Utf8 : Ascii;

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_]*(?:\[-?[0-9]{1,9}(?:,-?[0-9]{1,9})*\]|\.[A-Za-z_][A-Za-z0-9_]*)*\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex PathSyntax();

    public AdsTag(PlcTagRequest tag)
    {
        Tag = tag;
        if (string.IsNullOrWhiteSpace(tag.Id) || tag.Id.Length > 256 || string.IsNullOrEmpty(tag.Address) ||
            tag.Address.Length > 255 || !PathSyntax().IsMatch(tag.Address))
            throw PlcException.Address("Invalid TwinCAT symbol path or tag ID.");
        if (tag.ByteOrder is not (ByteOrder.Device or ByteOrder.LittleEndian) ||
            tag.WordOrder is not (WordOrder.Device or WordOrder.LowFirst) ||
            tag.Text != null && (tag.DataType != PlcDataType.String || !Enum.IsDefined(tag.Text.Encoding) || !tag.Text.TrimTrailingNulls))
            throw PlcException.Conversion("ADS typed values are little-endian. STRING must be NUL-terminated.");
        if (tag.Count is < 1 or > 65536) throw PlcException.Capacity("Invalid ADS count.");
        if (tag.Count != 1 && tag.DataType is not (PlcDataType.Bytes or PlcDataType.String))
            throw PlcException.Unsupported("Select a single ADS symbol or indexed element.");
        (_type, Size) = tag.DataType switch
        {
            PlcDataType.Bool => (AdsDataTypeId.ADST_BIT, 1),
            PlcDataType.Int16 => (AdsDataTypeId.ADST_INT16, 2),
            PlcDataType.UInt16 => (AdsDataTypeId.ADST_UINT16, 2),
            PlcDataType.Int32 => (AdsDataTypeId.ADST_INT32, 4),
            PlcDataType.UInt32 => (AdsDataTypeId.ADST_UINT32, 4),
            PlcDataType.Int64 => (AdsDataTypeId.ADST_INT64, 8),
            PlcDataType.UInt64 => (AdsDataTypeId.ADST_UINT64, 8),
            PlcDataType.Float32 => (AdsDataTypeId.ADST_REAL32, 4),
            PlcDataType.Float64 => (AdsDataTypeId.ADST_REAL64, 8),
            PlcDataType.String when tag.Count > 1 => (AdsDataTypeId.ADST_STRING, tag.Count),
            PlcDataType.Bytes => (AdsDataTypeId.ADST_BIGTYPE, tag.Count),
            _ => throw PlcException.Unsupported("Unknown ADS type or invalid STRING capacity including NUL.")
        };
    }

    public void Check(IAdsSymbol symbol, bool write)
    {
        if (!string.Equals(Tag.Address, symbol.InstancePath, StringComparison.OrdinalIgnoreCase))
            throw PlcException.Frame("ADS metadata returned the wrong symbol.");
        if (write && symbol.IsReadOnly) throw PlcException.Address("Read-only ADS symbol.");
        if (symbol.Size != Size || symbol.DataTypeId != _type || symbol.IsPointer || symbol.IsReference ||
            Tag.DataType == PlcDataType.Bytes && !IsByteArray(symbol.TypeName))
            throw PlcException.Conversion("ADS symbol type or byte size mismatch.");
    }

    static bool IsByteArray(string name)
    {
        string type = name.Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();
        return type.StartsWith("ARRAY[", StringComparison.Ordinal) &&
            (type.EndsWith("]OFBYTE", StringComparison.Ordinal) || type.EndsWith("]OFUSINT", StringComparison.Ordinal));
    }

    public byte[] Encode(object? value)
    {
        if (value?.GetType() != RegisterCodec.ValueType(Tag)) throw PlcException.Conversion("Wrong ADS value type.");
        if (value is bool flag) return [flag ? (byte)1 : (byte)0];
        if (value is byte[] bytes)
            return bytes.Length == Size ? bytes.ToArray() : throw PlcException.Conversion("ADS array size mismatch.");
        var data = new byte[Size];
        if (value is string text)
        {
            try
            {
                if (text.Length >= Size || text.Contains('\0') || Text.GetByteCount(text) >= Size)
                    throw PlcException.Conversion("STRING needs one spare byte for the terminator.");
                Text.GetBytes(text, data);
            }
            catch (EncoderFallbackException) { throw PlcException.Conversion("ADS text is not representable."); }
            return data;
        }
        var words = Codec.Encode(Tag, value);
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(i * 2), words[i]);
        return data;
    }

    public object Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length != Size) throw PlcException.Frame("ADS payload size mismatch.");
        if (Tag.DataType == PlcDataType.Bytes) return data.ToArray();
        if (Tag.DataType == PlcDataType.Bool)
            return data[0] switch { 0 => false, 1 => true, _ => throw PlcException.Frame("Invalid ADS BOOL.") };
        if (Tag.DataType == PlcDataType.String)
        {
            int end = data.IndexOf((byte)0);
            if (end < 0) throw PlcException.Frame("Missing ADS STRING terminator.");
            try { return Text.GetString(data[..end]); }
            catch (DecoderFallbackException) { throw PlcException.Conversion("Invalid ADS string encoding."); }
        }
        Span<ushort> words = stackalloc ushort[Size / 2];
        for (int i = 0; i < words.Length; i++) words[i] = BinaryPrimitives.ReadUInt16LittleEndian(data[(i * 2)..]);
        return Codec.Decode(Tag, words);
    }
}
