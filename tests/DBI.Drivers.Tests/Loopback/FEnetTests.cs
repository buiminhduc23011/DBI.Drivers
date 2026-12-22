using DBI.Drivers.Core;
using DBI.Drivers.LS;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public sealed class FEnetTests
{
    static FEnetOptions Settings(TcpPeer peer, LsCpu cpu = LsCpu.XgkCpuH) =>
        new(new("127.0.0.1", peer.Port), cpu, WordOrder.LowFirst);
    static readonly PlcTagRequest M0 = new("m", "%MW0", PlcDataType.UInt16);
    const string Word = "54000200000001000400254D5730";
    const string Value = "5500020008010000010002009519";

    // Build only the envelope of additional vectors. The contract and p. 7-6 example use literal headers.
    static string Frame(string data, bool response, byte cpu = 0xa0, ushort id = 0, byte location = 0, bool sum = true)
    {
        var body = Hex(data);
        var h = Hex("4C5349532D584754000000000000000000000000");
        h[12] = cpu;
        h[13] = response ? (byte)0x11 : (byte)0x33;
        h[14] = (byte)id;
        h[15] = (byte)(id / 256);
        h[16] = (byte)body.Length;
        h[17] = (byte)(body.Length / 256);
        h[18] = location;
        if (sum) h[19] = (byte)h.Sum(b => (int)b);
        return Convert.ToHexString(h) + data;
    }

    [Fact]
    public async Task Xgt_continuous_read_p7_6_with_XBL_EMTA_header()
    {
        await using var peer = new TcpPeer(Script((
            "4C5349532D58475400000000A03300011000003F 54001400000001000400254D42300200",
            "4C5349532D58475400000208A01100010E000126 5500140000000000010002000102")));
        await using var client = new FEnetClient(Settings(peer, LsCpu.XgbXbcH) with
        {
            ExpectedModuleLocation = 1, InitialInvokeId = 256, CpuEncoding = FEnetCpuEncoding.XblEmtaV12
        });
        Assert.Null(client.LastPlcInfo);
        await client.ConnectAsync();
        Assert.Equal(new byte[] { 1, 2 }, await client.ReadBytesAsync("%MB0", 2));
        Assert.Equal((ushort)0x0802, client.LastPlcInfo);
    }

    [Theory]
    [InlineData(LsCpu.XgkCpuH, 0xa0, "M0")]
    [InlineData(LsCpu.XgkCpuS, 0xa0, "M000")]
    [InlineData(LsCpu.XgiCpuH, 0xa4, "%MW0")]
    [InlineData(LsCpu.XgbXbcH, 0xb0, "M0")]
    [InlineData(LsCpu.XgbXecH, 0xb4, "%MW0")]
    public async Task Family_code_and_invoke_rollover(LsCpu cpu, byte code, string name)
    {
        await using var peer = new TcpPeer(Script(
            (Frame(Word, false, code, 65535), Frame(Value, true, code, 65535)),
            (Frame(Word, false, code), Frame(Value, true, code))));
        await using var client = new FEnetClient(Settings(peer, cpu) with { InitialInvokeId = 65535 });
        await client.ConnectAsync();
        for (int i = 0; i < 2; i++)
            Assert.Equal(6549, (await client.ReadAsync<ushort>(M0 with { Address = name })).GetValueOrThrow());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(19)]
    [InlineData(20)]
    [InlineData(22)]
    [InlineData(26)]
    [InlineData(28)]
    [InlineData(30)]
    public async Task Wrong_header_or_body_rejected_even_if_checksum_is_valid(int wrong)
    {
        var response = Hex(Frame(Value, true));
        response[wrong]++;
        if (wrong < 19) response[19]++;
        await using var peer = new TcpPeer(Script((Frame(Word, false), Convert.ToHexString(response))));
        await using var client = new FEnetClient(Settings(peer) with { ExpectedModuleLocation = 0 });
        await client.ConnectAsync();
        Assert.Equal(PlcErrorKind.Frame, (await client.ReadAsync<ushort>(M0)).Error?.Kind);
        Assert.Null(client.LastPlcInfo);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    [Fact]
    public async Task Explicit_zero_checksum_and_NAK_preserve_session()
    {
        await using var peer = new TcpPeer(Script(
            (Frame("58001400000001000400254D42330300AABBCC", false, sum: false),
             Frame("590014000000FFFF2100", true, sum: false)),
            (Frame(Word, false, id: 1, sum: false), Frame(Value, true, id: 1, sum: false))));
        await using var client = new FEnetClient(Settings(peer) with { Checksum = FEnetChecksum.ReservedZero });
        await client.ConnectAsync();
        var ex = await Assert.ThrowsAsync<PlcException>(() => client.WriteBytesAsync("%MB3", new byte[] { 0xaa, 0xbb, 0xcc }));
        Assert.Equal(0x21u, ex.Error.NativeCode);
        Assert.False(ex.WriteMayHaveExecuted);
        Assert.True((await client.ReadAsync<ushort>(M0)).IsGood);
    }

    [Fact]
    public async Task Xgk_bit_offset_and_data_follow_all_names()
    {
        const string names = "0200 0700254D5832373634 0700254D5832373635";
        await using var peer = new TcpPeer(Script(
            (Frame("580000000000" + names + "010001010000", false), Frame("59000000000000000200", true)),
            (Frame("540000000000" + names, false, id: 1), Frame("55000000000000000200010001010000", true, id: 1)),
            (Frame("540000000000" + names, false, id: 2), Frame("55000000000000000200010002010000", true, id: 2))));
        await using var client = new FEnetClient(Settings(peer));
        await client.ConnectAsync();
        var tag = new PlcTagRequest("relay", "%MX2764", PlcDataType.Bool, 2);
        bool[] bits = [true, false];
        Assert.True((await client.WriteAsync(tag, bits)).IsSuccess);
        Assert.Equal(bits, (await client.ReadAsync<bool[]>(tag)).GetValueOrThrow());
        Assert.Equal(PlcErrorKind.Frame, (await client.ReadAsync<bool[]>(tag)).Error?.Kind);
    }

    [Fact]
    public async Task Xgi_rack_and_slot_are_part_of_group_key()
    {
        await using var peer = new TcpPeer(Script(
            (Frame("54000200000001000800254957302E302E33", false, 0xa4), Frame(Value, true, 0xa4)),
            (Frame("54000200000001000800254957302E312E30", false, 0xa4, 1),
             Frame("550002000000000001000200FEFF", true, 0xa4, 1))));
        await using var client = new FEnetClient(Settings(peer, LsCpu.XgiCpuH));
        await client.ConnectAsync();
        var tag = M0 with { Address = "%IW0.0.3" };
        var result = await client.ReadManyAsync([tag, tag with { Count = 2 }, tag with { Address = "%IW0.1.0" }, tag]);
        Assert.Equal((ushort)6549, result.Results[0].GetValueOrThrow());
        Assert.Equal(PlcErrorKind.Address, result.Results[1].Error?.Kind);
        Assert.Equal((ushort)65534, result.Results[2].GetValueOrThrow());
        Assert.Equal(result.Results[0].Value, result.Results[3].Value);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(tag, (ushort)0)).Outcome);
    }

    [Fact]
    public async Task Xgb_split_read_changes_word_to_byte_offset_without_splitting_writes()
    {
        const string data = "55001400000000000100E000";
        await using var peer = new TcpPeer(Script(
            (Frame("54001400000001000600254442323030E000", false, 0xb0),
             Frame(data + string.Concat(Enumerable.Repeat("3412", 112)), true, 0xb0)),
            (Frame("54000200000001000600254457323132", false, 0xb0, 1), Frame(Value, true, 0xb0, 1))));
        await using var client = new FEnetClient(Settings(peer, LsCpu.XgbXbcH));
        await client.ConnectAsync();
        var tag = M0 with { Address = "D100", Count = 113 };
        Assert.Equal(PlcErrorKind.Capacity, (await client.WriteAsync(tag, new ushort[113])).Error?.Kind);
        var result = await client.ReadManyAsync([tag, tag with { Address = "D211", Count = 2 }]);
        Assert.Equal(113, Assert.IsType<ushort[]>(result.Results[0].GetValueOrThrow()).Length);
        Assert.Equal(new ushort[] { 0x1234, 6549 }, result.Results[1].GetValueOrThrow());
    }

    [Theory]
    [InlineData(LsCpu.XgkCpuH, "D32767", "D32768")]
    [InlineData(LsCpu.XgkCpuH, "%DB65535", "%DX0")]
    [InlineData(LsCpu.XgkCpuS, "D19999", "D20000")]
    [InlineData(LsCpu.XgkCpuS, "%MX32767", "%MX172C")]
    [InlineData(LsCpu.XgiCpuH, "%MW131071", "M0")]
    [InlineData(LsCpu.XgiCpuH, "%WW65535", "%WB0")]
    [InlineData(LsCpu.XgiCpuH, "%RW32767", "%DW0")]
    [InlineData(LsCpu.XgiCpuH, "%QW127.15.3", "%QW128.0.0")]
    [InlineData(LsCpu.XgbXbcH, "D10239", "D10240")]
    [InlineData(LsCpu.XgbXbcH, "%MX16383", "%MX16384")]
    [InlineData(LsCpu.XgbXecH, "%MW8191", "%MW8192")]
    [InlineData(LsCpu.XgbXecH, "%IW15.15.3", "%QW16.0.0")]
    public void Syntax_and_span_boundaries(LsCpu cpu, string end, string invalid)
    {
        LsAddress.Parse(cpu, end);
        Assert.Throws<PlcException>(() => LsAddress.Parse(cpu, end, 2));
        Assert.Throws<PlcException>(() => LsAddress.Parse(cpu, invalid));
    }

    [Fact]
    public async Task Bad_profile_or_unit_fails_before_io()
    {
        await using var peer = new TcpPeer();
        Assert.Throws<ArgumentException>(() => new FEnetClient(Settings(peer) with { CpuEncoding = FEnetCpuEncoding.XblEmtaV12 }));
        await using var client = new FEnetClient(Settings(peer));
        Assert.Equal(PlcErrorKind.Address, (await client.ReadAsync<ushort>(M0 with { Address = "%MB0" })).Error?.Kind);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(M0 with { Address = "F1" }, (ushort)1)).Outcome);
        await Assert.ThrowsAsync<PlcException>(() => client.ReadBytesAsync("D0", 1));
        await Assert.ThrowsAsync<PlcException>(() => client.ReadBytesAsync("%DB0", 1401));
        Assert.False(peer.Pending);
    }
}
