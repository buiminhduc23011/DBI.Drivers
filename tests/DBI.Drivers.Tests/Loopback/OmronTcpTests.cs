using System.Net.Sockets;
using DBI.Drivers.Omron;
using DBI.Drivers.Omron.Exceptions;
using DBI.Drivers.Omron.TCP;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public class OmronTcpTests
{
    const string Hello = "46494E53 0000000C 00000000 00000000 00000000";
    const string Welcome = "46494E53 00000010 00000001 00000000 0000000B 00000016";
    const string Read = "0101 82 000A 00 0002";

    static async Task Negotiate(NetworkStream s, CancellationToken ct)
    {
        await ExpectAsync(s, Hello, ct);
        foreach (byte b in Hex(Welcome)) await s.WriteAsync(new[] { b }, ct);
    }

    static async Task Exchange(NetworkStream s, CancellationToken ct, string expected, string response,
        string route = "C00002000B00001600", bool stale = false)
    {
        var command = Hex(expected);
        var request = new byte[26 + command.Length];
        await s.ReadExactlyAsync(request, ct);
        var sid = request[25];
        Assert.Equal(Hex($"46494E53 {18 + command.Length:X8} 00000002 00000000 800002001600000B00 {sid:X2} {expected}"), request);
        if (stale) sid ^= 0xff;
        var reply = Hex($"46494E53 {18 + Hex(response).Length:X8} 00000002 00000000 {route} {sid:X2} {response}");
        await s.WriteAsync(reply.AsMemory(0, 7), ct);
        await s.WriteAsync(reply.AsMemory(7), ct);
    }

    [Fact]
    public async Task Negotiated_nodes_dm_and_write_with_end_code_keep_stream_in_sync()
    {
        await using var peer = new TcpPeer(async (s, ct) =>
        {
            await Negotiate(s, ct);
            await Exchange(s, ct, Read, "0101 0000 56781234");
            await Exchange(s, ct, "0102 82 000A 00 0002 56781234", "0102 0000");
            await Exchange(s, ct, Read, "0101 1103");
            await Exchange(s, ct, "0101 31 0001 00 0002", "0101 0000 0100");
        });
        using var client = new OmronClient("127.0.0.1", peer.Port);
        client.Connect();
        Assert.Throws<ArgumentOutOfRangeException>(() => client.ReadDM(0, 500));
        Assert.Equal(0x12345678, client.ReadDMInt(10));
        client.WriteDMInt(10, 0x12345678);
        var error = Assert.Throws<FinsEndCodeException>(() => client.ReadDM(10, 2));
        Assert.Equal(0x11, error.MainCode);
        Assert.Equal(3, error.SubCode);
        Assert.True(client.IsConnected);
        Assert.Equal(new[] { true, false }, client.ReadWR(1, 2));
        client.Disconnect();
        client.Dispose();
        client.Dispose();
    }

    [Theory]
    [InlineData("46494E53 0000000C 00000001 00000000 0000000B 00000016")]
    [InlineData("46494E53 00000010 00000001 00000000 00000000 00000016")]
    [InlineData("46494E53 00000010 00000001 00000000 0000000B 0000000B")]
    [InlineData("46494E53 00000010 00000001 00000000 0000000B 000000FF")]
    [InlineData("46494E53 00000010 00000001 00000000 0000010B 00000016")]
    public async Task Invalid_negotiation_is_not_a_live_session(string reply)
    {
        await using var peer = new TcpPeer(Script((Hello, reply)));
        using var client = new FinsTcpMaster("127.0.0.1", peer.Port);
        Assert.Throws<ArgumentException>(client.Connect);
        Assert.False(client.IsConnected);
    }

    [Theory]
    [InlineData("01010000 5678", "C00002000B00001600", false)]
    [InlineData("01010000 567812340000", "C00002000B00001600", false)]
    [InlineData("01010000 56781234", "C00002000C00001600", false)]
    [InlineData("01010000 56781234", "C00002000B00001700", false)]
    [InlineData("01010000 56781234", "C00002000B00001600", true)]
    [InlineData("01020000 56781234", "C00002000B00001600", false)]
    public async Task Invalid_payload_or_correlation_closes_socket(string body, string route, bool stale)
    {
        await using var peer = new TcpPeer(async (s, ct) =>
        {
            await Negotiate(s, ct);
            await Exchange(s, ct, Read, body, route, stale);
            Assert.Equal(0, await s.ReadAsync(new byte[1], ct));
        });
        using var client = new OmronClient("127.0.0.1", peer.Port);
        client.Connect();
        Assert.Throws<FinsException>(() => client.ReadDM(10, 2));
        Assert.False(client.IsConnected);
    }

    [Theory]
    [InlineData("0101 31 0001 00 0002", "0101 0000 0102", false)]
    [InlineData("0102 82 000A 00 0001 0011", "0102 0000 0011", true)]
    public async Task Bad_bit_or_write_payload_is_not_accepted(string cmd, string answer, bool write)
    {
        await using var peer = new TcpPeer(async (s, ct) =>
        {
            await Negotiate(s, ct);
            await Exchange(s, ct, cmd, answer);
        });
        using var client = new OmronClient("127.0.0.1", peer.Port);
        client.Connect();
        if (write) Assert.Throws<FinsException>(() => client.WriteDM(10, [17]));
        else Assert.Throws<FinsException>(() => client.ReadWR(1, 2));
        Assert.False(client.IsConnected);
    }

    [Fact]
    public async Task A_new_negotiation_recovers_after_a_truncated_response()
    {
        await using var peer = new TcpPeer(async (s, ct) =>
        {
            await Negotiate(s, ct);
            await s.ReadExactlyAsync(new byte[34], ct);
            await s.WriteAsync(Hex("46494E53 0000001A 00000002 00000000 C000"), ct);
        }, async (s, ct) =>
        {
            await Negotiate(s, ct);
            await Exchange(s, ct, Read, "0101 0000 00010002");
        });
        using var client = new OmronClient("127.0.0.1", peer.Port);
        client.Connect();
        Assert.Throws<IOException>(() => client.ReadDM(10, 2));
        Assert.False(client.IsConnected);
        client.Connect();
        Assert.Equal(new short[] { 1, 2 }, client.ReadDM(10, 2));
    }

    [Fact]
    public async Task Timeout_with_partial_header_drops_socket()
    {
        await using var peer = new TcpPeer(async (s, ct) =>
        {
            await Negotiate(s, ct);
            await s.ReadExactlyAsync(new byte[34], ct);
            await s.WriteAsync(Hex("46494E53 0000001A"), ct);
            Assert.Equal(0, await s.ReadAsync(new byte[1], ct));
        });
        using var client = new OmronClient("127.0.0.1", peer.Port);
        client.Connect();
        Assert.ThrowsAny<IOException>(() => client.ReadDM(10, 2));
        Assert.False(client.IsConnected);
    }
}
