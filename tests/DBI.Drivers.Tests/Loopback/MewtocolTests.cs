using DBI.Drivers.Core;
using DBI.Drivers.Panasonic;
using static DBI.Drivers.Tests.Contract.OmronHostLinkContract;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public sealed class MewtocolTests
{
    static MewtocolOptions Serial(TcpPeer peer, PanasonicCpu cpu = PanasonicCpu.Fp0rC14, byte station = 1) =>
        new(SimulatedSerial(new("127.0.0.1", peer.Port)), cpu, station, WordOrder.LowFirst);
    static readonly PlcTagRequest Input = new("sensor", "X0", PlcDataType.Bool);
    static readonly PlcTagRequest Data = new("value", "DT100", PlcDataType.UInt16);

    [Fact]
    public async Task Manual_1_4_X0_RCS_and_single_WCS()
    {
        await using var peer = new TcpPeer(Script(
            (AsHex("%01#RCSX00001D"), AsHex("%01$RC120")),
            (AsHex("%01#WCSY001F05E"), AsHex("%01$WC14"))));
        await using var client = new MewtocolClient(Serial(peer));
        await client.ConnectAsync();
        Assert.True((await client.ReadAsync<bool>(Input)).GetValueOrThrow());
        Assert.True((await client.WriteAsync(Input with { Address = "Y1f" }, false)).IsSuccess);
    }

    [Fact]
    public async Task FpX_multi_contact_boundary_includes_value_after_each_address()
    {
        await using var peer = new TcpPeer(Script(
            (AsHex("%99#RCP3R009ER009FR010024"), AsHex("%99$RC10120")),
            (AsHex("%99#WCP3R009E1R009F0R0100111"), AsHex("%99$WC15"))));
        await using var client = new MewtocolClient(Serial(peer, PanasonicCpu.FpXC30, 99));
        await client.ConnectAsync();
        var tag = Input with { Address = "R9E", Count = 3 };
        var result = await client.ReadManyAsync([tag, Input with { Address = "R100" }, tag]);
        Assert.Equal(new[] { true, false, true }, (bool[])result.Results[0].GetValueOrThrow());
        Assert.True((bool)result.Results[1].GetValueOrThrow());
        Assert.True((await client.WriteAsync(tag, new bool[] { true, false, true })).IsSuccess);
    }

    [Fact]
    public async Task Extended_header_contact_words_and_link_registers_use_different_fields()
    {
        await using var peer = new TcpPeer(Script(
            (AsHex("<10#RCCR001000111F"), AsHex("<10$RC7856341200")),
            (AsHex("<10#WCCR001000117856341212"), AsHex("<10$WC0D")),
            (AsHex("<10#RDL000000000044"), AsHex("<10$RDFFFF0F")),
            (AsHex("<10#WDL0000000000FFFF41"), AsHex("<10!651F")),
            (AsHex("<10#RDL000000000044"), AsHex("<10$RD00000F"))));
        await using var client = new MewtocolClient(Serial(peer, PanasonicCpu.FpXC14, 10) with { Header = MewtocolHeader.Extended });
        await client.ConnectAsync();
        var tag = new PlcTagRequest("r", "WR10", PlcDataType.UInt32);
        Assert.Equal(0x12345678u, (await client.ReadAsync<uint>(tag)).GetValueOrThrow());
        Assert.True((await client.WriteAsync(tag, 0x12345678u)).IsSuccess);
        var link = new PlcTagRequest("link", "LD0", PlcDataType.Int16);
        Assert.Equal(-1, (await client.ReadAsync<short>(link)).GetValueOrThrow());
        var rejected = await client.WriteAsync(link, (short)-1);
        Assert.Equal(PlcWriteOutcome.Rejected, rejected.Outcome);
        Assert.Equal(0x65u, rejected.Error?.NativeCode);
        Assert.Equal(0, (await client.ReadAsync<short>(link)).GetValueOrThrow());
    }

    [Fact]
    public async Task Standard_frame_splits_at_27_read_registers_and_rejects_25_register_write()
    {
        await using var peer = new TcpPeer(Script(
            (AsHex("%01#RDD001000012651"), AsHex("%01$RD" + string.Concat(Enumerable.Repeat("3412", 27)) + "12")),
            (AsHex("%01#RDD001270012755"), AsHex("%01$RD78561A"))));
        await using var client = new MewtocolClient(Serial(peer));
        await client.ConnectAsync();
        var tooBig = await client.WriteAsync(Data with { Count = 25 }, new ushort[25]);
        Assert.Equal(PlcWriteOutcome.NotSent, tooBig.Outcome);
        Assert.Equal(PlcErrorKind.Capacity, tooBig.Error?.Kind);
        var batch = await client.ReadManyAsync([Data with { Count = 28 }, Data with { Address = "DT126", DataType = PlcDataType.UInt32 }]);
        var vector = (ushort[])batch.Results[0].GetValueOrThrow();
        Assert.All(vector[..27], v => Assert.Equal(0x1234, v));
        Assert.Equal(0x5678, vector[27]);
        Assert.Equal(0x56781234u, batch.Results[1].GetValueOrThrow());
    }

    [Fact]
    public async Task Contact_limit_eight_even_with_extended_header()
    {
        await using var peer = new TcpPeer(Script(
            (AsHex("<01#RCP8L0000L0001L0002L0003L0004L0005L0006L000767"), AsHex("<01$RC1000000108")),
            (AsHex("<01#RCSL000818"), AsHex("<01$RC038"))));
        await using var client = new MewtocolClient(Serial(peer) with { Header = MewtocolHeader.Extended });
        await client.ConnectAsync();
        var tag = new PlcTagRequest("link", "L0", PlcDataType.Bool, 9);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(tag, new bool[9])).Outcome);
        Assert.Equal(new[] { true, false, false, false, false, false, false, true, false },
            (await client.ReadAsync<bool[]>(tag)).GetValueOrThrow());
    }

    [Theory]
    [InlineData("%02$RC123")]
    [InlineData("<01$RC139")]
    [InlineData("%01$RD127")]
    [InlineData("%01$RC11")]
    [InlineData("%01$RC1010")]
    [InlineData("%01$RC223")]
    [InlineData("%01!6X6B")]
    [InlineData("%01!65432")]
    [InlineData("%01#RC127")]
    [InlineData("%01$RC1**")]
    [InlineData("%01$RC100")]
    [InlineData("%01$RC1ZZ")]
    [InlineData("%01$RC1&")]
    public async Task Malformed_response(string line)
    {
        await using var peer = new TcpPeer(Script((AsHex("%01#RCSX00001D"), AsHex(line))));
        await using var client = new MewtocolClient(Serial(peer));
        await client.ConnectAsync();
        Assert.Equal(PlcErrorKind.Frame, (await client.ReadAsync<bool>(Input)).Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    [Fact]
    public async Task Invalid_register_hex_does_not_produce_zero()
    {
        await using var peer = new TcpPeer(Script((AsHex("%01#RDD001000010055"), AsHex("%01$RD00ZZ16"))));
        await using var client = new MewtocolClient(Serial(peer));
        await client.ConnectAsync();
        var read = await client.ReadAsync<ushort>(Data);
        Assert.Equal(PlcErrorKind.Frame, read.Error?.Kind);
        Assert.Throws<PlcException>(() => read.GetValueOrThrow());
    }

    [Theory]
    [InlineData(PanasonicCpu.Fp0rC14, "DT12312", "R255F")]
    [InlineData(PanasonicCpu.Fp0rC32, "DT32762", "X109F")]
    [InlineData(PanasonicCpu.FpXC14, "DT12284", "L127F")]
    [InlineData(PanasonicCpu.FpXC30, "DT32764", "Y109F")]
    [InlineData(PanasonicCpu.Fp7Cps3Re, "DT89999", "R999F")]
    [InlineData(PanasonicCpu.Fp7Cps4Re, "DT65535", "X511F")]
    public async Task Profile_bounds_and_contact_format_before_open(PanasonicCpu cpu, string lastWord, string lastBit)
    {
        await using var peer = new TcpPeer();
        await using var client = new MewtocolClient(Serial(peer, cpu));
        foreach (var tag in new[] { Input with { Address = lastBit }, Data with { Address = lastWord } })
        {
            Assert.Equal(PlcErrorKind.Disconnected, (await client.ReadAsync<object>(tag)).Error?.Kind);
            Assert.Equal(PlcErrorKind.Address, (await client.ReadAsync<object>(tag with { Count = 2 })).Error?.Kind);
        }
        foreach (string addr in new[] { "RA0", "RAA", "R001G", "R-1", "R00000", "X1.2", "DT0", "R" })
            Assert.Equal(PlcErrorKind.Address, (await client.ReadAsync<bool>(Input with { Address = addr })).Error?.Kind);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(Input, true)).Outcome);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(Data with { Address = "WX1" }, (ushort)1)).Outcome);
        Assert.False(peer.Pending);
    }

    [Fact]
    public async Task Fp7_extended_largest_write_and_read_fit_single_frame()
    {
        string data = string.Concat(Enumerable.Repeat("FF80", 507));
        string write = "<01#WDD0000000506" + data + "42";
        string response = "<01$RD" + data + "0100020004";
        await using var peer = new TcpPeer(Script(
            (AsHex(write), AsHex("<01$WD0A")),
            (AsHex("<01#RDD000000050841"), AsHex(response))));
        await using var client = new MewtocolClient(new(new PlcConnectionOptions("127.0.0.1", peer.Port),
            PanasonicCpu.Fp7Cps3Re, 1, WordOrder.LowFirst) { Header = MewtocolHeader.Extended });
        await client.ConnectAsync();
        var tag = Data with { Address = "DT0", Count = 507 };
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(tag with { Count = 508 }, new ushort[508])).Outcome);
        Assert.True((await client.WriteAsync(tag, Enumerable.Repeat((ushort)0x80ff, 507).ToArray())).IsSuccess);
        var words = (await client.ReadAsync<ushort[]>(tag with { Count = 509 })).GetValueOrThrow();
        Assert.All(words[..507], word => Assert.Equal(0x80ff, word));
        Assert.Equal(new ushort[] { 1, 2 }, words[507..]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unexpected_suffix_or_missing_delimiter(bool missing)
    {
        string line = missing ? new string('A', 118) : "%01$RD951912\r%01$RD951912\r";
        // A stream test guarantees both replies are in one buffer even when TCP would split them.
        var stream = new BufferedReply(System.Text.Encoding.ASCII.GetBytes(line));
        await using var client = new MewtocolClient(new(new PlcStreamOptions(_ => ValueTask.FromResult<Stream>(stream)),
            PanasonicCpu.Fp0rC14, 1, WordOrder.LowFirst));
        await client.ConnectAsync();
        Assert.Equal(PlcErrorKind.Frame, (await client.ReadAsync<ushort>(Data)).Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    sealed class BufferedReply(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Assert.Equal(AsHex("%01#RDD001000010055"), Convert.ToHexString(buffer.Span));
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task Station_and_transport_validation()
    {
        await using var peer = new TcpPeer();
        var lan = new PlcConnectionOptions("127.0.0.1", peer.Port);
        Assert.Throws<ArgumentException>(() => new MewtocolClient(Serial(peer, station: 0)));
        Assert.Throws<ArgumentException>(() => new MewtocolClient(Serial(peer, station: 100)));
        Assert.Throws<ArgumentException>(() => new MewtocolClient(Serial(peer) with { Connection = lan }));
        Assert.Throws<ArgumentException>(() => new MewtocolClient(Serial(peer, PanasonicCpu.Fp7Cps3Re, 2) with { Connection = lan }));
        Assert.False(peer.Pending);
    }
}
