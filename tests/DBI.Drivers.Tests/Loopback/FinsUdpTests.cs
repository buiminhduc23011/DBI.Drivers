using System.Net;
using System.Net.Sockets;
using DBI.Drivers.Core;
using DBI.Drivers.Omron.Fins;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public class FinsUdpTests
{
    const string Request = "800002 000200 000500 ";
    const string Response = "C00002 000500 000200 ";
    static readonly PlcTagRequest Tag = new("d", "DM10", PlcDataType.UInt16);
    static UdpClient Peer() => new(new IPEndPoint(IPAddress.Loopback, 0));
    static FinsUdpClient Create(UdpClient server, byte sid = 0, int timeout = 2000, int retries = 0)
        => new(new(new("127.0.0.1", ((IPEndPoint)server.Client.LocalEndPoint!).Port)
        {
            TransactionTimeout = TimeSpan.FromMilliseconds(timeout),
            ReadRetries = retries,
            RetryDelay = TimeSpan.FromMilliseconds(5)
        }, 2, 5) { InitialSid = sid, EmBanks = 2 });

    static async Task<IPEndPoint> Expect(UdpClient peer, string expected)
    {
        var rx = await peer.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(Hex(Request + expected), rx.Buffer);
        return rx.RemoteEndPoint;
    }

    [Fact]
    public async Task W342_example_DM10_to_DM19_duplicate_tag_concurrent_callers_and_sid_wrap()
    {
        using var peer = Peer();
        using var other = Peer();
        await using var client = Create(peer, 255);
        await client.ConnectAsync();
        Assert.Equal(PlcConnectionState.Open, client.State);
        var first = client.ReadManyAsync([Tag with { Count = 10 }, Tag, Tag with { Address = "DM19" }]);
        var second = client.ReadAsync<uint>(new("w", "WR5", PlcDataType.UInt32));
        var remote = await Expect(peer, "FF 0101 82 000A00 000A");
        string response = "0101 0000 0001 0002 0003 0004 0005 0006 0007 0008 0009 000A";
        await other.SendAsync(Hex(Response + "FF 0101 1103"), remote);
        await peer.SendAsync(Hex(Response + "FE 0101 1103"), remote);
        await peer.SendAsync(Hex(Response + "FF " + response), remote);
        var read = (await first).Results;
        Assert.Equal(Enumerable.Range(1, 10).Select(i => (ushort)i), Assert.IsType<ushort[]>(read[0].Value));
        Assert.Equal((ushort)1, read[1].Value);
        Assert.Equal((ushort)10, read[2].Value);
        var next = await Expect(peer, "00 0101 B1 000500 0002");
        Assert.NotEqual(remote.Port, next.Port);
        await peer.SendAsync(Hex(Response + "FF " + response), next);
        await peer.SendAsync(Hex(Response + "00 0101 0000 5678 1234"), next);
        Assert.Equal(0x12345678u, (await second).GetValueOrThrow());
        Assert.Equal(PlcConnectionState.Communicating, client.State);
        Assert.Equal(0, peer.Available);
    }

    [Fact]
    public async Task Ethernet_maximum_reply_splits_after_999_words_without_losing_overlap()
    {
        using var peer = Peer();
        await using var client = Create(peer);
        await client.ConnectAsync();
        var pending = client.ReadManyAsync([Tag with { Count = 1000 }, new("cross", "DM1008", PlcDataType.UInt32)]);
        var addr = await Expect(peer, "00 010182000A0003E7");
        byte[] data = [.. Hex(Response + "00 01010000"), .. new byte[1996], 0x56, 0x78];
        await peer.SendAsync(data, addr);
        addr = await Expect(peer, "01 01018203F1000001");
        await peer.SendAsync(Hex(Response + "01 010100001234"), addr);
        var result = (await pending).Results;
        Assert.Equal(0x12345678u, result[1].GetValueOrThrow());
        Assert.Equal(1000, Assert.IsType<ushort[]>(result[0].Value).Length);
        Assert.Equal(0, peer.Available);
    }

    [Theory]
    [InlineData("CIO10.13", "30000A0D")]
    [InlineData("W5.00", "31000500")]
    [InlineData("H511.14", "3201FF0E")]
    [InlineData("AR448.15", "3301C00F")]
    [InlineData("EM1:15.15", "21000F0F")]
    [InlineData("DM10.15", "02000A0F")]
    public async Task One_byte_per_bit_across_word_boundary(string address, string wire)
    {
        using var peer = Peer();
        await using var client = Create(peer);
        var tag = new PlcTagRequest("b", address, PlcDataType.Bool, 2);
        await client.ConnectAsync();
        var write = client.WriteAsync(tag, new[] { true, false });
        var addr = await Expect(peer, "00 0102 " + wire + " 0002 0100");
        await peer.SendAsync(Hex(Response + "00 0102 0000"), addr);
        Assert.True((await write).IsSuccess);
        var read = client.ReadAsync<bool[]>(tag);
        addr = await Expect(peer, "01 0101 " + wire + " 0002");
        await peer.SendAsync(Hex(Response + "01 0101 0000 0100"), addr);
        Assert.Equal(new[] { true, false }, (await read).GetValueOrThrow());
    }

    [Theory]
    [InlineData("TIM4095", "89 0FFF00")]
    [InlineData("CNT7", "89 800700")]
    [InlineData("HR42", "B2 002A00")]
    [InlineData("CIO6143", "B0 17FF00")]
    [InlineData("AR447", "B3 01BF00")]
    [InlineData("E1:32767", "A1 7FFF00")]
    public async Task Word_address_vectors(string address, string wire)
    {
        using var peer = Peer();
        await using var client = Create(peer);
        await client.ConnectAsync();
        var read = client.ReadAsync<ushort>(Tag with { Address = address });
        var addr = await Expect(peer, "00 0101 " + wire + " 0001");
        await peer.SendAsync(Hex(Response + "00 0101 0000 8000"), addr);
        Assert.Equal(32768, (await read).GetValueOrThrow());
    }

    [Fact]
    public async Task Rejects_invalid_node_area_bank_type_and_span_before_io()
    {
        using var peer = Peer();
        await using var client = Create(peer);
        foreach (byte dest in new byte[] { 0, 5, 255 })
            Assert.Throws<ArgumentException>(() => new FinsUdpClient(new(new("127.0.0.1", 1), dest, 5)));
        await client.ConnectAsync();
        foreach (string address in new[] { "CIO6144", "DM1.2.3", "E:2", "EM2:1", "DM+1", "W1.0", "AR-5", "CNT99999" })
            Assert.Equal(PlcErrorKind.Address, (await client.ReadAsync<ushort>(Tag with { Address = address })).Error?.Kind);
        foreach (string a in new[] { "WR511", "HR511", "A447", "DM32767", "T100", "CNT0" })
            Assert.False((await client.ReadAsync<int>(new("x", a, PlcDataType.Int32))).IsGood);
        foreach (string a in new[] { "CIO6143.15", "AR447.15", "DM0.16", "W0", "T10.1" })
            Assert.False((await client.ReadAsync<bool[]>(new("x", a, PlcDataType.Bool, 2))).IsGood);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(Tag with { Address = "AR447" }, (ushort)5)).Outcome);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(Tag with { Count = 998 }, new ushort[998])).Outcome);
        Assert.Equal(0, peer.Available);
    }

    [Theory]
    [InlineData("80000200050000020000 010100000001")]
    [InlineData("C0000200150000020000 010100000001")]
    [InlineData("C0000200050000030000 010100000001")]
    [InlineData("C0000200050000021000 010100000001")]
    [InlineData("C0000200050000020000 010200000001")]
    [InlineData("C0000200050000020000 0101000000")]
    [InlineData("C0000200050000020000 01010000000100")]
    [InlineData("C000020005")]
    public async Task Invalid_datagram_is_not_accepted_or_stitched(string invalid)
    {
        using var peer = Peer();
        await using var client = Create(peer);
        await client.ConnectAsync();
        var read = client.ReadAsync<ushort>(Tag);
        var addr = await Expect(peer, "00 010182000A000001");
        await peer.SendAsync(Hex(invalid), addr);
        Assert.Equal(PlcErrorKind.Frame, (await read).Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    [Fact]
    public async Task End_codes_and_cpu_alarm_are_distinct_from_frame_loss()
    {
        using var peer = Peer();
        await using var client = Create(peer);
        await client.ConnectAsync();
        var read = client.ReadAsync<ushort>(Tag);
        var addr = await Expect(peer, "00 010182000A000001");
        await peer.SendAsync(Hex(Response + "00 0101 1103"), addr);
        Assert.Equal(0x1103u, (await read).Error?.NativeCode);
        var write = client.WriteAsync(Tag, (ushort)123);
        addr = await Expect(peer, "01 010282000A000001007B");
        await peer.SendAsync(Hex(Response + "01 0102 2101"), addr);
        Assert.Equal(PlcWriteOutcome.Rejected, (await write).Outcome);
        write = client.WriteAsync(Tag, (ushort)123);
        addr = await Expect(peer, "02 010282000A000001007B");
        await peer.SendAsync(Hex(Response + "02 0102 0040"), addr);
        Assert.Equal(PlcWriteOutcome.Unknown, (await write).Outcome);
        Assert.Equal(0x40u, (await write).Error?.NativeCode);
        Assert.Equal(PlcConnectionState.Communicating, client.State);
        var flag = client.ReadAsync<bool>(new("done", "C7", PlcDataType.Bool));
        addr = await Expect(peer, "03 0101098007000001");
        await peer.SendAsync(Hex(Response + "03 0101 0000 02"), addr);
        Assert.Equal(PlcErrorKind.Frame, (await flag).Error?.Kind);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Lost_write_and_reconnect_reject_delayed_reply(bool cancel)
    {
        using var peer = Peer();
        await using var client = Create(peer, timeout: cancel ? 2000 : 250, retries: 1);
        using var cts = new CancellationTokenSource();
        await client.ConnectAsync();
        var write = client.WriteAsync(Tag, (ushort)42, cts.Token);
        var old = await Expect(peer, "00 010282000A000001002A");
        if (cancel) await cts.CancelAsync();
        Assert.Equal(PlcWriteOutcome.Unknown, (await write).Outcome);
        Assert.Equal(cancel ? PlcErrorKind.Cancelled : PlcErrorKind.Timeout, (await write).Error?.Kind);
        Assert.Equal(0, peer.Available);
        await client.ConnectAsync();
        var read = client.ReadAsync<ushort>(Tag);
        var addr = await Expect(peer, "01 010182000A000001");
        await peer.SendAsync(Hex(Response + "00 0102 0000"), addr);
        await peer.SendAsync(Hex(Response + "01 0101 0000 002A"), addr);
        Assert.Equal(42, (await read).GetValueOrThrow());
        var pending = client.ReadAsync<ushort>(Tag);
        await Expect(peer, "02 010182000A000001");
        await client.DisposeAsync();
        Assert.False((await pending).IsGood);
        await client.DisposeAsync();
        Assert.Equal(PlcConnectionState.Disposed, client.State);
    }
}
