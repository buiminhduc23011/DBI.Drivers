using DBI.Drivers.Core;
using DBI.Drivers.LS;
using static DBI.Drivers.Tests.Contract.CnetContract;
using static DBI.Drivers.Tests.Contract.OmronHostLinkContract;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public sealed class CnetTests
{
    static CnetOptions Options(TcpPeer peer, LsCpu cpu = LsCpu.XgbXbcH, byte station = 1) =>
        new(SimulatedSerial(new("127.0.0.1", peer.Port)), cpu, WordOrder.LowFirst, station);

    [Theory]
    [InlineData(LsCpu.XgbXbcH, CnetBlockReply.WithBlockCount, "\u00060ArSB010412345678\u0003EA")]
    [InlineData(LsCpu.XgkCpuS, CnetBlockReply.ByteCountOnly, "\u00060ArSB0412345678\u000389")]
    public async Task Xgb_page_7_11_and_Xgt_page_7_14(LsCpu cpu, CnetBlockReply mode, string reply)
    {
        await using var peer = new TcpPeer(Script(
            (Bytes("\u00050ArSB06%MW00002\u0004A2"), Bytes(reply)),
            (Bytes("\u00050AwSB06%MW0000212345678\u00044B"), Bytes("\u00060AwSB\u000386"))));
        await using var client = new CnetClient(Options(peer, cpu, 10) with { BlockReply = mode });
        await client.ConnectAsync();
        var tag = new PlcTagRequest("data", "M0", PlcDataType.UInt32);
        var batch = await client.ReadManyAsync([tag, tag, new("one", "M1", PlcDataType.UInt16)]);
        Assert.Equal(0x56781234u, batch.Results[0].GetValueOrThrow());
        Assert.Equal((ushort)0x5678, batch.Results[2].GetValueOrThrow());
        Assert.True((await client.WriteAsync(tag, 0x56781234u)).IsSuccess);
    }

    [Fact]
    public async Task Page_7_7_word_and_uppercase_without_bcc()
    {
        await using var peer = new TcpPeer(Script(
            (Bytes("\u000501WSS0106%MW23000FF\u0004"), Bytes("\u000601WSS\u0003")),
            (Bytes("\u000501RSS0106%MW230\u0004"), Bytes("\u000601RSS010200FF\u0003"))));
        await using var client = new CnetClient(Options(peer) with { UseBcc = false });
        await client.ConnectAsync();
        var tag = new PlcTagRequest("word", "%MW230", PlcDataType.UInt16);
        Assert.True((await client.WriteAsync(tag, (ushort)255)).IsSuccess);
        Assert.Equal(255, (await client.ReadAsync<ushort>(tag)).GetValueOrThrow());
    }

    [Theory]
    [InlineData(LsCpu.XgiCpuH)]
    [InlineData(LsCpu.XgbXecH)]
    public async Task Iec_individual_bits_include_data_lengths_and_strict_values(LsCpu cpu)
    {
        const string request = "\u00051FrSS0206%MX01506%MX016\u000487";
        await using var peer = new TcpPeer(Script(
            (Bytes(request), Bytes("\u00061FrSS0201010100\u00037D")),
            (Bytes("\u00051FwSS0206%MX0150106%MX01600\u00044D"), Bytes("\u00061FwSS\u00039D")),
            (Bytes(request), Bytes("\u00061FrSS0201010102\u00037F"))));
        await using var client = new CnetClient(Options(peer, cpu, 31));
        await client.ConnectAsync();
        var tag = new PlcTagRequest("flags", "%MX15", PlcDataType.Bool, 2);
        var result = (await client.ReadAsync<bool[]>(tag)).GetValueOrThrow();
        Assert.Equal(new[] { true, false }, result);
        Assert.True((await client.WriteAsync(tag, result)).IsSuccess);
        Assert.Equal(PlcErrorKind.Frame, (await client.ReadAsync<bool[]>(tag)).Error?.Kind);
    }

    [Theory]
    [InlineData("\u000601rSB0412345678\u000379")]
    [InlineData("\u000602rSB010412345678\u0003DB")]
    [InlineData("\u000601rSS010412345678\u0003EB")]
    [InlineData("\u000601rSB020412345678\u0003DB")]
    [InlineData("\u000601rSB010512345678\u0003DB")]
    [InlineData("\u000601rSB01041234567G\u0003E9")]
    [InlineData("\u000601rSB01041234567\u0003A2")]
    [InlineData("\u000701rSB010412345678\u0003DB")]
    [InlineData("\u000601rSB010412345678\u000300")]
    [InlineData("\u000601rSB010412345678\u0003XX")]
    [InlineData("\u001501rSB012\u000313")]
    public async Task Malformed_responses_drop_the_stream(string text)
    {
        await using var peer = new TcpPeer(Script((Bytes("\u000501rSB06%MW00002\u000492"), Bytes(text))));
        await using var client = new CnetClient(Options(peer));
        await client.ConnectAsync();
        var result = await client.ReadAsync<int>(new("m", "M0", PlcDataType.Int32));
        Assert.Equal(PlcErrorKind.Frame, result.Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    [Fact]
    public async Task Split_read_and_no_implicit_write_split()
    {
        string data = "\u000601rSB0178" + string.Concat(Enumerable.Repeat("1234", 60)) + "\u000399";
        await using var peer = new TcpPeer(Script(
            (Bytes("\u000501rSB06%DW0003C\u00049D"), Bytes(data)),
            (Bytes("\u000501rSS0106%DW060\u00049F"), Bytes("\u000601rSS01025678\u00031F"))));
        await using var client = new CnetClient(Options(peer));
        await client.ConnectAsync();
        var tag = new PlcTagRequest("all", "D0", PlcDataType.UInt16, 61);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(tag, new ushort[61])).Outcome);
        var values = (await client.ReadAsync<ushort[]>(tag)).GetValueOrThrow();
        Assert.All(values[..60], n => Assert.Equal(0x1234, n));
        Assert.Equal(0x5678, values[60]);
    }

    [Fact]
    public async Task Bad_station_ambiguous_bit_and_model_limits_do_not_send()
    {
        await using var peer = new TcpPeer();
        Assert.Throws<ArgumentException>(() => new CnetClient(Options(peer, station: 32)));
        await using var client = new CnetClient(Options(peer, LsCpu.XgkCpuH));
        Assert.Equal(PlcErrorKind.Unsupported,
            (await client.WriteAsync(new("bit", "%MX10", PlcDataType.Bool), true)).Error?.Kind);
        Assert.Equal(PlcErrorKind.Address,
            (await client.ReadAsync<ushort>(new("range", "D20000", PlcDataType.UInt16))).Error?.Kind);
        Assert.False(peer.Pending);
    }
}
