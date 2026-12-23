using DBI.Drivers.Core;
using DBI.Drivers.Fatek;
using static DBI.Drivers.Tests.Contract.FbsContract;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public sealed class FbsTests
{
    static FbsClient Open(TcpPeer peer, byte station = 1) => new(new(new PlcConnectionOptions("127.0.0.1", peer.Port), station)
        { InputCount = 64, OutputCount = 40 });

    [Fact]
    public async Task Appendix_one_vectors_for_discrete_io_and_registers()
    {
        await using var peer = new TcpPeer(Script(
            (Frame("014406X00504E"), Frame("014400101101E")),
            (Frame("014504Y000010010B"), Frame("01450FC")),
            (Frame("014603R0001275"), Frame("0146010A57FC4000189")),
            (Frame("014702WY0008AAAA555580"), Frame("01470FE"))));
        await using var client = Open(peer);
        await client.ConnectAsync();
        var bits = await client.ReadAsync<bool[]>(new("in", "X0050", PlcDataType.Bool, 6));
        Assert.Equal(new[] { false, true, false, true, true, false }, bits.GetValueOrThrow());
        Assert.True((await client.WriteAsync(new("out", "Y0", PlcDataType.Bool, 4),
            new[] { true, false, false, true })).IsSuccess);
        var batch = await client.ReadManyAsync([new("a", "R12", PlcDataType.UInt32), new("b", "R14", PlcDataType.UInt16),
            new("a", "r00012", PlcDataType.UInt16)]);
        Assert.Equal(0x7FC410A5u, batch.Results[0].GetValueOrThrow());
        Assert.Equal((ushort)1, batch.Results[1].GetValueOrThrow());
        Assert.Equal((ushort)0x10A5, batch.Results[2].GetValueOrThrow());
        Assert.True((await client.WriteAsync(new("words", "WY8", PlcDataType.UInt16, 2),
            new ushort[] { 0xAAAA, 0x5555 })).IsSuccess);
    }

    [Fact]
    public async Task Reject_inconsistent_printed_checksum_for_command_47()
    {
        await using var peer = new TcpPeer(Script((Frame("014702WY0008AAAA555580"), Frame("01470FF"))));
        await using var client = Open(peer);
        await client.ConnectAsync();
        var response = await client.WriteAsync(new("words", "WY8", PlcDataType.UInt16, 2), new ushort[] { 0xAAAA, 0x5555 });
        Assert.Equal(PlcWriteOutcome.Unknown, response.Outcome);
        Assert.Equal(PlcErrorKind.Frame, response.Error?.Kind);
    }

    [Fact]
    public async Task Word_and_contact_split_limits_no_write_splitting()
    {
        await using var peer = new TcpPeer(Script(
            (Frame("014640R0000073"), Frame("01460" + new string('0', 256) + "FD")),
            (Frame("014601R000647A"), Frame("01460FFFF15")),
            (Frame("014400M000038"), Frame("01440" + new string('0', 256) + "FB")),
            (Frame("014401M025646"), Frame("0144012C"))));
        await using var client = Open(peer);
        await client.ConnectAsync();
        var words = new PlcTagRequest("words", "R0", PlcDataType.UInt16, 65);
        var bits = new PlcTagRequest("bits", "M0", PlcDataType.Bool, 257);
        Assert.Equal(PlcErrorKind.Capacity, (await client.WriteAsync(words, new ushort[65])).Error?.Kind);
        Assert.Equal(PlcErrorKind.Capacity, (await client.WriteAsync(bits, new bool[257])).Error?.Kind);
        var data = await client.ReadManyAsync([words, bits]);
        var w = (ushort[])data.Results[0].GetValueOrThrow();
        var m = (bool[])data.Results[1].GetValueOrThrow();
        Assert.Equal(65535, w[64]);
        Assert.Equal(0, w[63]);
        Assert.True(m[256]);
        Assert.False(m[255]);
    }

    [Fact]
    public async Task Hexadecimal_station_decimal_register()
    {
        await using var peer = new TcpPeer(Script((Frame("FE4601D03999AA"), Frame("FE460ABCD31"))));
        await using var client = Open(peer, 254);
        await client.ConnectAsync();
        Assert.Equal((ushort)0xABCD, (await client.ReadAsync<ushort>(new("d", "D3999", PlcDataType.UInt16))).GetValueOrThrow());
    }

    [Fact]
    public async Task Raw_timers_counters_and_shared_contact_words_are_distinct()
    {
        await using var peer = new TcpPeer(Script(
            (Frame("014601RT0255A0"), Frame("01460FFFF15")),
            (Frame("014601RC019996"), Frame("0146010A5D4")),
            (Frame("014602WM00089B"), Frame("01460AAAA5555D5"))));
        await using var client = Open(peer);
        await client.ConnectAsync();
        var result = await client.ReadManyAsync([new("t", "RT255", PlcDataType.UInt16),
            new("c", "RC199", PlcDataType.UInt16), new("lo", "WM8", PlcDataType.UInt16), new("hi", "WM24", PlcDataType.UInt16)]);
        Assert.Equal(new ushort[] { 65535, 0x10A5, 0xAAAA, 0x5555 }, result.Results.Select(r => (ushort)r.GetValueOrThrow()));
    }

    [Theory]
    [InlineData("X64", true)]
    [InlineData("X1", false)]
    [InlineData("WX1", false)]
    [InlineData("Y40", true)]
    [InlineData("WY32", false)]
    [InlineData("M1912", true)]
    [InlineData("S1000", true)]
    [InlineData("T256", true)]
    [InlineData("RC200", false)]
    [InlineData("R3840", false)]
    [InlineData("R8072", false)]
    [InlineData("D4000", false)]
    [InlineData("R000000", false)]
    [InlineData("R10.1", false)]
    [InlineData("R+1", false)]
    [InlineData("R1 ", false)]
    public async Task Invalid_read_before_connect(string address, bool bit)
    {
        await using var peer = new TcpPeer();
        await using var client = Open(peer);
        var read = await client.ReadAsync<object>(new("bad", address, bit ? PlcDataType.Bool : PlcDataType.UInt16));
        Assert.Equal(PlcErrorKind.Address, read.Error?.Kind);
    }

    [Fact]
    public async Task Reject_unicast_reserved_numbers_and_protected_writes()
    {
        await using var peer = new TcpPeer();
        Assert.Throws<ArgumentException>(() => Open(peer, 0));
        Assert.Throws<ArgumentException>(() => Open(peer, 255));
        await using var client = Open(peer);
        Assert.Equal(PlcErrorKind.Address, (await client.WriteAsync(new("in", "X0", PlcDataType.Bool), true)).Error?.Kind);
        foreach (string address in new[] { "WX0", "RT0", "RC0", "R5000", "R8071" })
            Assert.Equal(PlcErrorKind.Address, (await client.WriteAsync(new("ro", address, PlcDataType.UInt16), (ushort)4)).Error?.Kind);
    }

    [Theory]
    [InlineData("024601995D6")]
    [InlineData("014401995D3")]
    [InlineData("014601995D6")]
    [InlineData("01460199A0")]
    [InlineData("01460000ZE7")]
    [InlineData("0146A03E")]
    [InlineData("0146B0F")]
    [InlineData("")]
    public async Task Bad_station_command_checksum_data_length_or_status_disconnects(string response)
    {
        await using var peer = new TcpPeer(Script((Frame("014601R0010071"), Frame(response))));
        await using var client = Open(peer);
        await client.ConnectAsync();
        var value = await client.ReadAsync<ushort>(new("x", "R100", PlcDataType.UInt16));
        Assert.Equal(PlcErrorKind.Frame, value.Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    [Fact]
    public async Task Bad_bit_is_a_frame_error_not_true()
    {
        await using var peer = new TcpPeer(Script((Frame("014401M000039"), Frame("0144022D"))));
        await using var client = Open(peer);
        await client.ConnectAsync();
        Assert.Equal(PlcErrorKind.Frame, (await client.ReadAsync<bool>(new("x", "M0", PlcDataType.Bool))).Error?.Kind);
    }

    [Fact]
    public async Task Rejection_preserves_native_status_and_connection()
    {
        await using var peer = new TcpPeer(Script((Frame("014701R00012000135"), Frame("0147402"))));
        await using var client = Open(peer);
        await client.ConnectAsync();
        var result = await client.WriteAsync(new("r", "R12", PlcDataType.UInt16), (ushort)1);
        Assert.Equal(PlcWriteOutcome.Rejected, result.Outcome);
        Assert.Equal(4u, result.Error?.NativeCode);
        Assert.Equal(PlcConnectionState.Communicating, client.State);
    }
}
