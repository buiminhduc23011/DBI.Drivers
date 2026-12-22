using System.Buffers.Binary;
using System.Text;

namespace DBI.Drivers.Core.Registers;

/// <summary>Converts native 16-bit register values. The protocol must specify both native orders.</summary>
public sealed class RegisterCodec
{
    readonly ByteOrder _bytes;
    readonly WordOrder _words;

    public RegisterCodec(ByteOrder bytes, WordOrder words)
    {
        if (bytes is not (ByteOrder.LittleEndian or ByteOrder.BigEndian)) throw new ArgumentOutOfRangeException(nameof(bytes));
        if (words is not (WordOrder.LowFirst or WordOrder.HighFirst)) throw new ArgumentOutOfRangeException(nameof(words));
        _bytes = bytes;
        _words = words;
    }

    public static int Units(PlcTagRequest tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        if (string.IsNullOrWhiteSpace(tag.Id) || tag.Id.Length > 256) throw PlcException.Address("Invalid tag ID.");
        if (string.IsNullOrEmpty(tag.Address) || tag.Address.Length > 256) throw PlcException.Address("Invalid address.");
        if (tag.Count is < 1 or > 65536) throw PlcException.Capacity("Invalid element count.");
        if (!Enum.IsDefined(tag.ByteOrder) || !Enum.IsDefined(tag.WordOrder)) throw PlcException.Conversion("Invalid order.");
        if (tag.Text is not null && (tag.DataType != PlcDataType.String || !Enum.IsDefined(tag.Text.Encoding)))
            throw PlcException.Conversion("Invalid string options.");
        if (tag.DataType is PlcDataType.String or PlcDataType.Bytes)
        {
            if (tag.Count % 2 != 0 || tag.WordOrder != WordOrder.Device)
                throw PlcException.Conversion("Use an even byte count and native word order for fixed fields.");
            return tag.Count / 2;
        }
        if (tag.DataType == PlcDataType.Bool && (tag.ByteOrder != ByteOrder.Device || tag.WordOrder != WordOrder.Device))
            throw PlcException.Conversion("Bit access has no byte or word order.");
        return tag.Count * Width(tag.DataType);
    }

    static int Width(PlcDataType type) => type switch
    {
        PlcDataType.Bool or PlcDataType.Int16 or PlcDataType.UInt16 => 1,
        PlcDataType.Int32 or PlcDataType.UInt32 or PlcDataType.Float32 => 2,
        PlcDataType.Int64 or PlcDataType.UInt64 or PlcDataType.Float64 => 4,
        _ => throw PlcException.Unsupported("Unsupported register type.")
    };

    public static Type ValueType(PlcTagRequest tag)
    {
        Type type = tag.DataType switch
        {
            PlcDataType.Bool => typeof(bool),
            PlcDataType.Int16 => typeof(short),
            PlcDataType.UInt16 => typeof(ushort),
            PlcDataType.Int32 => typeof(int),
            PlcDataType.UInt32 => typeof(uint),
            PlcDataType.Int64 => typeof(long),
            PlcDataType.UInt64 => typeof(ulong),
            PlcDataType.Float32 => typeof(float),
            PlcDataType.Float64 => typeof(double),
            PlcDataType.String => typeof(string),
            PlcDataType.Bytes => typeof(byte[]),
            _ => throw PlcException.Unsupported("Unsupported register type.")
        };
        return tag.Count == 1 || tag.DataType is PlcDataType.Bytes or PlcDataType.String ? type : type.MakeArrayType();
    }

    static Encoding TextEncoding(PlcTagRequest tag) => tag.Text?.Encoding == PlcEncoding.Utf8
        ? new UTF8Encoding(false, true)
        : Encoding.GetEncoding("us-ascii", EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

    bool LowFirst(PlcTagRequest tag) => (tag.WordOrder == WordOrder.Device ? _words : tag.WordOrder) == WordOrder.LowFirst;
    bool Little(PlcTagRequest tag) => (tag.ByteOrder == ByteOrder.Device ? _bytes : tag.ByteOrder) == ByteOrder.LittleEndian;
    ushort Order(PlcTagRequest tag, ushort value) => tag.ByteOrder == ByteOrder.Device || tag.ByteOrder == _bytes
        ? value : BinaryPrimitives.ReverseEndianness(value);

    public object Decode(PlcTagRequest tag, ReadOnlySpan<ushort> units)
    {
        if (units.Length != Units(tag)) throw PlcException.Frame("Unexpected unit count.");
        if (tag.DataType is PlcDataType.Bytes or PlcDataType.String)
        {
            var data = new byte[tag.Count];
            for (int i = 0; i < units.Length; i++)
            {
                if (Little(tag)) BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2 * i), units[i]);
                else BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(2 * i), units[i]);
            }
            if (tag.DataType == PlcDataType.Bytes) return data;
            try
            {
                var text = TextEncoding(tag).GetString(data);
                return tag.Text?.TrimTrailingNulls == false ? text : text.TrimEnd('\0');
            }
            catch (DecoderFallbackException) { throw PlcException.Conversion("Invalid text data."); }
        }

        int width = Width(tag.DataType);
        var array = tag.Count == 1 ? null : Array.CreateInstance(ValueType(tag).GetElementType()!, tag.Count);
        for (int i = 0; i < tag.Count; i++)
        {
            ulong raw = 0;
            for (int w = 0; w < width; w++)
                raw |= (ulong)Order(tag, units[i * width + w]) << (16 * (LowFirst(tag) ? w : width - w - 1));
            var value = Scalar(tag.DataType, raw);
            if (array is null) return value;
            array.SetValue(value, i);
        }
        return array!;
    }

    static object Scalar(PlcDataType type, ulong raw) => type switch
    {
        PlcDataType.Bool when raw <= 1 => raw == 1,
        PlcDataType.Bool => throw PlcException.Frame("Invalid binary state."),
        PlcDataType.Int16 => unchecked((short)raw),
        PlcDataType.UInt16 => (ushort)raw,
        PlcDataType.Int32 => unchecked((int)raw),
        PlcDataType.UInt32 => (uint)raw,
        PlcDataType.Int64 => unchecked((long)raw),
        PlcDataType.UInt64 => raw,
        PlcDataType.Float32 when BitConverter.UInt32BitsToSingle((uint)raw) is var f && float.IsFinite(f) => f,
        PlcDataType.Float64 when BitConverter.UInt64BitsToDouble(raw) is var d && double.IsFinite(d) => d,
        _ => throw PlcException.Conversion("Non-finite or unsupported value.")
    };

    public ushort[] Encode(PlcTagRequest tag, object? value)
    {
        int length = Units(tag);
        if (value is null || value.GetType() != ValueType(tag)) throw PlcException.Conversion("Value type does not match tag.");
        if (value is Array input && input.Length != tag.Count) throw PlcException.Conversion("Array length does not match tag.");
        var units = new ushort[length];
        if (value is byte[] or string)
        {
            var data = value as byte[] ?? new byte[tag.Count];
            if (value is string text)
            {
                try
                {
                    var encoding = TextEncoding(tag);
                    if (text.Length > data.Length || encoding.GetByteCount(text) > data.Length)
                        throw PlcException.Conversion("String exceeds field size.");
                    encoding.GetBytes(text, data);
                }
                catch (EncoderFallbackException) { throw PlcException.Conversion("String is not representable."); }
            }
            for (int i = 0; i < length; i++)
                units[i] = Little(tag) ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2 * i))
                                       : BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(2 * i));
            return units;
        }

        int width = Width(tag.DataType);
        for (int i = 0; i < tag.Count; i++)
        {
            object item = value is Array values ? values.GetValue(i)! : value;
            ulong raw = item switch
            {
                bool b => b ? 1UL : 0,
                short s => unchecked((ushort)s),
                ushort s => s,
                int n => unchecked((uint)n),
                uint n => n,
                long l => unchecked((ulong)l),
                ulong l => l,
                float f when float.IsFinite(f) => BitConverter.SingleToUInt32Bits(f),
                double d when double.IsFinite(d) => BitConverter.DoubleToUInt64Bits(d),
                _ => throw PlcException.Conversion("Non-finite or unsupported value.")
            };
            for (int w = 0; w < width; w++)
                units[i * width + w] = Order(tag, (ushort)(raw >> (16 * (LowFirst(tag) ? w : width - w - 1))));
        }
        return units;
    }
}
