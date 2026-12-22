using DBI.Drivers.Siemens;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Unit;

public class SiemensValueTests
{
    [Theory]
    [InlineData("V100.7", "DB1.DBX100.7", 100, 7)]
    [InlineData("vb20", "DB1.DBB20", 20, -1)]
    [InlineData("VW2", "DB1.DBW2", 2, -1)]
    [InlineData("VD14", "DB1.DBD14", 14, -1)]
    public void V_memory_maps_to_DB1(string address, string resolved, int offset, int bit)
    {
        Assert.Equal(resolved, PlcConverters.ResolveAddress(address));
        foreach (var text in new[] { address, resolved })
        {
            PlcConverters.ParseAddress(text, out var area, out var number, out int start, out int bitIndex);
            Assert.Equal((PlcAreaType.DataBlock, 1, offset, bit), (area, number, start, bitIndex));
        }
    }

    [Theory]
    [InlineData("V1.8")]
    [InlineData("V1")]
    [InlineData("VW2")]
    [InlineData("DB1.DBX3.11")]
    [InlineData("DB1.DBW4")]
    [InlineData("M-1.1")]
    public void Invalid_bit_addresses_fail_locally(string address)
        => Assert.Throws<FormatException>(() => PlcConverters.ParseAddress(address, "Bool", out _, out _, out _, out _));

    [Fact]
    public void Legacy_block_heuristic_separates_DB_numbers_gap_and_timer_units()
    {
        var blocks = SiemensS7Client.BuildReadBlocks([
            new() { Address = "VB0", DataType = "ByteArray", Length = 118 },
            new() { Address = "DB1.DBW118", DataType = "Word" },
            new() { Address = "VW120", DataType = "Word" },
            new() { Address = "VW155", DataType = "Word" },
            new() { Address = "DB2.DBB0", DataType = "Byte" },
            new() { Address = "C1", DataType = "Word" },
            new() { Address = "C2", DataType = "Word" },
            new() { Address = "T1", DataType = "Word" }
        ]);
        Assert.Equal(new[] { 120, 2, 2, 1, 2, 1 }, blocks.Select(b => b.Length));
        Assert.Equal(new[] { 1, 1, 1, 2, 0, 0 }, blocks.Select(b => b.AreaNumber));
        Assert.Equal(PlcAreaType.Counter, blocks[4].AreaType);
        Assert.Equal(PlcAreaType.Timer, blocks[5].AreaType);
    }

    [Fact]
    public void S7_values_use_big_endian_bytes_and_explicit_string_header()
    {
        Assert.Equal(-2, PlcTypeConverter.ToInt32(Hex("FFFFFFFE"), 0));
        Assert.Equal(Hex("3FC00000"), PlcTypeConverter.SingleToBytes(1.5f));
        Assert.Equal(1.5d, PlcTypeConverter.ToDouble(Hex("3FF8000000000000"), 0));
        Assert.Equal(Hex("05024142000000"), PlcTypeConverter.S7StringToByteArray("AB", 5));
        Assert.Equal("AB", PlcTypeConverter.S7StringFromByteArray(Hex("05024142000000"), 0, 5));
        Assert.Null(SiemensS7ValueCodec.ParseValueFromBuffer([0x41], 0, 0, "Real", 0, PlcAreaType.DataBlock));
        Assert.Equal((ushort)0x1234, SiemensS7ValueCodec.ParseValueFromBuffer([0x12, 0x34], 0, 0, "Word", 0, PlcAreaType.Timer));
    }
}
