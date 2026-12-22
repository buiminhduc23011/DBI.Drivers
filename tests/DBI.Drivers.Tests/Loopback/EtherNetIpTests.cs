using DBI.Drivers.Core;
using DBI.Drivers.EtherNetIP;
using static DBI.Drivers.Tests.Loopback.CipPeer;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public class EtherNetIpTests
{
    const string Get = "0E03 2001 2401 3001";
    const string Reply = "8E000000 2F00";
    const string GetPdu = "6F001800 78563412 00000000 0200000000000000 00000000 00000000 0000 0200 00000000 B200 0800 0E03200124013001";
    const string GoodPdu = "6F001600 78563412 00000000 0200000000000000 00000000 00000000 0000 0200 00000000 B200 0600 8E0000002F00";
    static EtherNetIpClient Create(int port, byte? slot = null, int retries = 0, int timeout = 3000,
        int max = 500) => new(new(new("127.0.0.1", port)
        {
            ReadRetries = retries, RetryDelay = TimeSpan.FromMilliseconds(5),
            TransactionTimeout = TimeSpan.FromMilliseconds(timeout)
        }) { BackplaneSlot = slot, MaxCipBytes = max }, new() { TrafficCapacity = 64 });

    [Fact]
    public void Logical_and_ansi_path_segments_are_little_endian_word_aligned_and_immutable()
    {
        Assert.Equal(Hex("21003412 25000001 3100CDAB"), CipPath.Logical(0x1234, 256, 0xabcd).ToArray());
        var path = CipPath.Symbol("ABC").Element(255).Element(256).Element(65536).Member("D");
        var mutable = path.ToArray();
        mutable[0] = 0;
        Assert.Equal(Hex("910341424300 28FF 29000001 2A0000000100 91014400"), path.ToArray());
        Assert.Throws<PlcException>(() => CipPath.Symbol("á"));
        Assert.Throws<PlcException>(() => CipPath.Symbol(new string('a', 255)).Member(new string('a', 255)));
    }

    [Fact]
    public async Task Exact_direct_frame_status_and_shutdown()
    {
        await using var peer = new TcpPeer(Script((Hello, Welcome), (GetPdu, GoodPdu),
            (Data(3, Get), Data(3, "8E000502 0521 0721")), (Data(4, Get), Data(4, Reply)),
            ("66000000 78563412 00000000 0500000000000000 00000000", "")));
        await using var client = Create(peer.Port);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        Assert.False(peer.Pending);
        await Task.WhenAll(client.ConnectAsync(), client.ConnectAsync());
        var result = await client.GetAttributeAsync(1, 1, 1);
        Assert.True(result.IsSuccess);
        Assert.Equal(Hex("2F00"), result.Data.ToArray());
        var error = await client.GetAttributeAsync(1, 1, 1);
        Assert.Equal(5, error.GeneralStatus);
        Assert.Equal(new ushort[] { 0x2105, 0x2107 }, error.AdditionalStatus);
        Assert.Equal(5u, error.Error?.NativeCode);
        Assert.True((await client.GetAttributeAsync(1, 1, 1)).IsSuccess);
        await client.DisconnectAsync();
        await client.DisposeAsync();
        await client.DisposeAsync();
        Assert.Equal(PlcConnectionState.Disposed, client.State);
        int completed = 0;
        await foreach (var e in client.Traffic!.ReadAllAsync()) if (e.Direction == TrafficDirection.Completed) completed++;
        Assert.Equal(5, completed);
    }

    [Fact]
    public async Task Backplane_slot_zero_is_explicit_including_an_odd_payload_pad()
    {
        await using var peer = new TcpPeer(Conversation(async p =>
        {
            await p.ExchangeAsync("5202 20062401 0A0C 0800 0E03200124013001 0100 0100", Reply);
            await p.ExchangeAsync("5202 20062401 0A0C 0900 1003200124013001FF 00 0100 0100", "D2000101 0402 0100");
        }));
        await using var client = Create(peer.Port, 0);
        await client.ConnectAsync();
        Assert.True((await client.GetAttributeAsync(1, 1, 1)).IsSuccess);
        var reply = await client.ExecuteAsync(new(0x10, CipPath.Logical(1, 1, 1), new byte[] { 255 }));
        Assert.True(reply.RouteError);
        Assert.Equal(0x204, Assert.Single(reply.AdditionalStatus));
        Assert.Equal(PlcConnectionState.Communicating, client.State);
    }

    [Fact]
    public async Task Invalid_path_or_length_never_reaches_peer()
    {
        await using var peer = new TcpPeer();
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(peer.Port, 17));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(peer.Port, max: 501));
        await using var client = Create(peer.Port, 1, max: 65);
        Assert.Equal(50, client.MaxRequestBytes);
        var message = new CipRequest(0x4d, CipPath.Symbol("A"), new byte[45]);
        await Assert.ThrowsAsync<PlcException>(() => client.ExecuteAsync(message));
        await Assert.ThrowsAsync<PlcException>(() => client.ExecuteAsync(new(0x8e, CipPath.Logical(1, 1))));
        Assert.False(peer.Pending);
    }

    [Theory]
    [InlineData("65000400 00000000 00000000 0100000000000000 00000000 01000000")]
    [InlineData("65000400 78563412 00000000 0100000000000000 00000000 02000000")]
    [InlineData("65000400 78563412 00000000 0100000000000000 00000000 01000100")]
    [InlineData("65000400 78563412 00000000 0200000000000000 00000000 01000000")]
    [InlineData("6500FFFF 78563412 00000000 0100000000000000 00000000")]
    [InlineData("65000000 00000000 69000000 0100000000000000 00000000")]
    public async Task Rejects_bad_registration_before_use(string response)
    {
        await using var peer = new TcpPeer(Script((Hello, response)));
        await using var client = Create(peer.Port);
        var error = await Assert.ThrowsAsync<PlcException>(() => client.ConnectAsync());
        if (response.Contains("69000000")) Assert.Equal(0x69u, error.Error.NativeCode);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    [Theory]
    [InlineData(0, 0x70)]
    [InlineData(2, 12)]
    [InlineData(4, 0)]
    [InlineData(12, 3)]
    [InlineData(20, 1)]
    [InlineData(24, 1)]
    [InlineData(30, 1)]
    [InlineData(32, 2)]
    [InlineData(34, 1)]
    [InlineData(36, 0xb1)]
    [InlineData(38, 5)]
    [InlineData(40, 0x90)]
    [InlineData(41, 1)]
    [InlineData(43, 2)]
    public async Task Rejects_correlation_cpf_and_cip_errors(int index, byte value)
    {
        var reply = Hex(GoodPdu);
        reply[index] = value;
        await using var peer = new TcpPeer(Script((Hello, Welcome), (GetPdu, Convert.ToHexString(reply))));
        await using var client = Create(peer.Port);
        await client.ConnectAsync();
        var error = await Assert.ThrowsAsync<PlcException>(() => client.GetAttributeAsync(1, 1, 1));
        Assert.Equal(PlcErrorKind.Frame, error.Error.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    [Fact]
    public async Task Invalid_session_requires_registration_and_read_retry_negotiates_again()
    {
        await using var peer = new TcpPeer(
            Script((Hello, Welcome), (GetPdu, "6F000000 00000000 64000000 0200000000000000 00000000")),
            Conversation(p => p.ExpectAsync(Get), false, 3),
            Conversation(p => p.ExchangeAsync(Get, Reply), true, 5));
        await using var client = Create(peer.Port, retries: 1);
        await client.ConnectAsync();
        var failure = await Assert.ThrowsAsync<PlcException>(() => client.GetAttributeAsync(1, 1, 1));
        Assert.Equal(0x64u, failure.Error.NativeCode);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        await client.ConnectAsync();
        Assert.True((await client.GetAttributeAsync(1, 1, 1)).IsSuccess);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Raw_command_is_never_replayed_after_timeout_or_cancellation(bool cancel)
    {
        using var cts = new CancellationTokenSource();
        await using var peer = new TcpPeer(async (s, ct) =>
        {
            var p = new CipPeer(s, ct);
            await p.StartAsync();
            await p.ExpectAsync("1003 200124013001 01");
            if (cancel) await cts.CancelAsync();
            Assert.Equal(0, await s.ReadAsync(new byte[1], ct));
        });
        await using var client = Create(peer.Port, retries: 2, timeout: cancel ? 3000 : 160);
        await client.ConnectAsync();
        var failure = await Assert.ThrowsAsync<PlcException>(() => client.ExecuteAsync(
            new(0x10, CipPath.Logical(1, 1, 1), new byte[] { 1 }), cts.Token));
        Assert.True(failure.WriteMayHaveExecuted);
        Assert.Equal(cancel ? PlcErrorKind.Cancelled : PlcErrorKind.Timeout, failure.Error.Kind);
        Assert.False(peer.Pending);
    }
}
