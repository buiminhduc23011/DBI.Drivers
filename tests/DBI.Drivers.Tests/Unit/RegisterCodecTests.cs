using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;

namespace DBI.Drivers.Tests.Unit;

public class RegisterCodecTests
{
    readonly RegisterCodec _codec = new(ByteOrder.LittleEndian, WordOrder.LowFirst);

    [Fact]
    public void Independent_vectors_for_native_and_reversed_orders()
    {
        var tag = new PlcTagRequest("id", "D0", PlcDataType.UInt32);
        Assert.Equal(0x12345678u, _codec.Decode(tag, [0x5678, 0x1234]));
        Assert.Equal(0x56781234u, _codec.Decode(tag with { WordOrder = WordOrder.HighFirst }, [0x5678, 0x1234]));
        Assert.Equal(0x34127856u, _codec.Decode(tag with { ByteOrder = ByteOrder.BigEndian }, [0x5678, 0x1234]));
        Assert.Equal(0.75f, _codec.Decode(tag with { DataType = PlcDataType.Float32 }, [0, 0x3F40]));
        Assert.Equal(-1L, _codec.Decode(tag with { DataType = PlcDataType.Int64 }, [65535, 65535, 65535, 65535]));
        Assert.Equal(new ushort[] { 0, 0, 0, 0x8000 }, _codec.Encode(tag with { DataType = PlcDataType.Int64 }, long.MinValue));
        Assert.Equal(new ushort[] { 0, 0, 0, 0x3ff0 }, _codec.Encode(tag with { DataType = PlcDataType.Float64 }, 1d));
        Assert.Equal(new ushort[] { 0xfffe, 0xffff, 1, 0 }, _codec.Encode(tag with { DataType = PlcDataType.Int32, Count = 2 }, new[] { -2, 1 }));
    }

    [Fact]
    public void String_and_raw_fields_are_fixed_size_without_silent_replacement()
    {
        var tag = new PlcTagRequest("id", "D2", PlcDataType.String, 4);
        Assert.Equal("12AB", _codec.Decode(tag, [0x3231, 0x4241]));
        Assert.Equal(new ushort[] { 0x4241, 0 }, _codec.Encode(tag, "AB"));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, _codec.Decode(tag with { DataType = PlcDataType.Bytes }, [0x0201, 0x0403]));
        Assert.Equal("đ", _codec.Decode(tag with { Text = new(PlcEncoding.Utf8) }, [0x91C4, 0]));
        Assert.Throws<PlcException>(() => _codec.Decode(tag, [0x00FF, 0]));
        Assert.Throws<PlcException>(() => _codec.Encode(tag, "đ"));
        Assert.Throws<PlcException>(() => _codec.Encode(tag, "12345"));
        Assert.Throws<PlcException>(() => _codec.Encode(tag with { Count = 3 }, "ABC"));
    }

    [Fact]
    public void Rejects_nonfinite_overflow_and_truncation()
    {
        var tag = new PlcTagRequest("id", "D0", PlcDataType.Float32);
        Assert.Throws<PlcException>(() => _codec.Decode(tag, [0, 0x7f80]));
        Assert.Throws<PlcException>(() => _codec.Encode(tag, float.NaN));
        Assert.Throws<PlcException>(() => _codec.Encode(tag with { DataType = PlcDataType.Float64 }, double.NegativeInfinity));
        Assert.Throws<PlcException>(() => _codec.Decode(tag, [0]));
        Assert.Throws<PlcException>(() => _codec.Encode(tag with { DataType = PlcDataType.Int16 }, 65536));
        Assert.Throws<PlcException>(() => RegisterCodec.Units(tag with { Count = int.MaxValue }));
    }
}
