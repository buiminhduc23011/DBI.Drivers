using System.Net;
using System.Net.Sockets;
using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.McProtocol;
using DBI.Drivers.Mitsubishi;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public class McTransportTests
{
    static string Bytes(string text) => Convert.ToHexString(Encoding.ASCII.GetBytes(text));
    const string Read = "500000FFFF0300 0C00 0000 01040000 640000A8 0100";
    const string Good = "D00000FFFF0300 0400 0000 9519";
    static readonly PlcTagRequest D = new("n", "D100", PlcDataType.UInt16);
    static MitsubishiClient Udp(UdpClient peer) => new(new(new("127.0.0.1", ((IPEndPoint)peer.Client.LocalEndPoint!).Port)
    {
        TransactionTimeout = TimeSpan.FromMilliseconds(800)
    }) { Transport = McTransport.Udp });

    [Fact]
    public async Task Ascii_octal_and_word_vectors()
    {
        await using var peer = new TcpPeer(Script(
            (Bytes("500000FF03FF000018000004010001X*0000100003"), Bytes("D00000FF03FF0000070000101")),
            (Bytes("500000FF03FF00001B000014010001Y*0000100003101"), Bytes("D00000FF03FF0000040000")),
            (Bytes("500000FF03FF000018000004010000W*0000FF0002"), Bytes("D00000FF03FF00000C0000ABCD0123"))));
        await using var client = new MitsubishiClient(new(new("127.0.0.1", peer.Port)) { Frame = McFrame.Ascii3EOctal });
        await client.ConnectAsync();
        var tag = new PlcTagRequest("bit", "X10", PlcDataType.Bool, 3);
        Assert.Equal(PlcErrorKind.Address, (await client.ReadAsync<bool[]>(tag with { Address = "X8" })).Error?.Kind);
        Assert.Equal(new[] { true, false, true }, (await client.ReadAsync<bool[]>(tag)).GetValueOrThrow());
        Assert.True((await client.WriteAsync(tag with { Address = "Y10" }, new[] { true, false, true })).IsSuccess);
        Assert.Equal(0x0123ABCDu, (await client.ReadAsync<uint>(new("hex", "Wff", PlcDataType.UInt32))).GetValueOrThrow());
        var longTag = new PlcTagRequest("arr", "D0", PlcDataType.UInt16, 481);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(longTag, new ushort[481])).Outcome);
    }

    [Theory]
    [InlineData("D00000FF03FF00000800000G11")]
    [InlineData("D00000FF03FF00000Z0000")]
    [InlineData("D00001FF03FF00000800000001")]
    [InlineData("D00000FF03FF000016C05100FF03FF0014010000")]
    public async Task Ascii_rejects_bad_digit_route_and_error_detail(string response)
    {
        await using var peer = new TcpPeer(Script((Bytes("500000FF03FF000018000004010000D*0001000001"), Bytes(response))));
        await using var client = new MitsubishiClient(new(new("127.0.0.1", peer.Port)) { Frame = McFrame.Ascii3EOctal });
        await client.ConnectAsync();
        Assert.Equal(PlcErrorKind.Frame, (await client.ReadAsync<ushort>(D)).Error?.Kind);
    }

    [Fact]
    public async Task Udp_reply_is_scoped_to_peer_and_local_port()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var foreign = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        await using var client = Udp(server);
        await client.ConnectAsync();
        var one = client.ReadAsync<ushort>(D, stop.Token);
        var first = await server.ReceiveAsync(stop.Token);
        Assert.Equal(Hex(Read), first.Buffer);
        await foreign.SendAsync(Hex("D00000FFFF0300040000000000"), first.RemoteEndPoint, stop.Token);
        await server.SendAsync(Hex(Good), first.RemoteEndPoint, stop.Token);
        Assert.Equal((ushort)6549, (await one).GetValueOrThrow());

        var two = client.WriteAsync(D, (ushort)0x4321, stop.Token);
        var second = await server.ReceiveAsync(stop.Token);
        Assert.NotEqual(first.RemoteEndPoint.Port, second.RemoteEndPoint.Port);
        Assert.Equal(Hex("500000FFFF0300 0E00 0000 01140000 640000A8 0100 2143"), second.Buffer);
        await server.SendAsync(Hex(Good), first.RemoteEndPoint, stop.Token);
        await server.SendAsync(Hex("D00000FFFF030002000000"), second.RemoteEndPoint, stop.Token);
        Assert.True((await two).IsSuccess);
    }

    [Theory]
    [InlineData("D00000FFFF03000400000095")]
    [InlineData(Good + "00")]
    [InlineData(Good + Good)]
    [InlineData("D000")]
    public async Task Udp_never_stitches_or_truncates_datagrams(string reply)
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        await using var client = Udp(server);
        await client.ConnectAsync();
        var read = client.ReadAsync<ushort>(D);
        var message = await server.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(2));
        await server.SendAsync(Hex(reply), message.RemoteEndPoint);
        Assert.Equal(PlcErrorKind.Frame, (await read).Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }
}
