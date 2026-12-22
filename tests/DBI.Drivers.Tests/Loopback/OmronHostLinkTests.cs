using DBI.Drivers.Core;
using DBI.Drivers.Omron.Fins;
using static DBI.Drivers.Tests.Contract.OmronHostLinkContract;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public class OmronHostLinkTests
{
    [Theory]
    [InlineData("@12FA004000000001010000199545*")] // FCS
    [InlineData("@13FA004000000001010000199545*")] // station
    [InlineData("@12FA0040000000010100001948*")] // truncated data
    [InlineData("@12FA00400000000102000043*")] // write ack for read
    [InlineData("@12FA004000000001010000GGGG40*")]
    [InlineData("@12FA004000000001010000199544!")]
    [InlineData("@12RD00199500*")] // C-mode
    [InlineData("@12FA004000000101010000199545*")] // SID
    public async Task Rejects_bad_fcs_unit_echo_encoding_or_variant(string line)
    {
        await using var peer = new TcpPeer(Script((AsHex("@12FA000000000010182000A0000010E*"), AsHex(line))));
        await using var client = new OmronHostLinkClient(new(SimulatedSerial(new("127.0.0.1", peer.Port)), 12));
        await client.ConnectAsync();
        var result = await client.ReadAsync<ushort>(new("d", "DM10", PlcDataType.UInt16));
        Assert.Equal(PlcErrorKind.Frame, result.Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    [Fact]
    public async Task Decimal_station_and_hex_wait_do_not_follow_the_same_radix()
    {
        await using var peer = new TcpPeer(Script((AsHex("@31FAF00000000010130000A0D000104*"),
            AsHex("@31FA0040000000010100000140*"))));
        var stream = SimulatedSerial(new("127.0.0.1", peer.Port));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OmronHostLinkClient(new(stream, 32)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OmronHostLinkClient(new(stream, 1) { ResponseWait10Ms = 16 }));
        await using var client = new OmronHostLinkClient(new(stream, 31) { ResponseWait10Ms = 15 });
        await client.ConnectAsync();
        var large = await client.WriteAsync(new("a", "DM0", PlcDataType.UInt16, 268), new ushort[268]);
        Assert.Equal(PlcErrorKind.Capacity, large.Error?.Kind);
        Assert.True((await client.ReadAsync<bool>(new("b", "CIO10.13", PlcDataType.Bool))).GetValueOrThrow());
    }
}
