using DBI.Drivers.Core;
using DBI.Drivers.Mitsubishi;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public class Fx3uTests
{
    static MitsubishiClient OpenClient(int port) => new(new(new("127.0.0.1", port)) { Model = MitsubishiModel.Fx3UEnetAdp });

    [Fact]
    public async Task Enet_adp_examples_from_sections_7_3_and_7_5()
    {
        await using var peer = new TcpPeer(Script(
            ("00 FF 0A00 64000000 204D 0800", "8000 01101001"),
            ("01 FF 0A00 00000000 2059 0100", "8100 9D22"),
            ("03 FF 0A00 64000000 2044 0300 341276980901", "8300"),
            ("00 FF 0A00 08000000 2058 0100", "8000 10"),
            ("02 FF 0A00 FF000000 2059 0100 10", "8200"),
            ("00 FF 0A00 00000000 204D 0000", "8000" + new string('0', 256))));
        await using var client = OpenClient(peer.Port);
        await client.ConnectAsync();
        Assert.Equal(new[] { false, true, true, false, true, false, false, true },
            (await client.ReadAsync<bool[]>(new("r", "M100", PlcDataType.Bool, 8))).GetValueOrThrow());
        Assert.Equal(0x229d, (await client.ReadAsync<ushort>(new("y", "Y000", PlcDataType.UInt16))).GetValueOrThrow());
        Assert.True((await client.WriteAsync(new("d", "D100", PlcDataType.UInt16, 3), new ushort[] { 0x1234, 0x9876, 0x0109 })).IsSuccess);
        Assert.True((await client.ReadAsync<bool>(new("x", "X10", PlcDataType.Bool))).GetValueOrThrow());
        Assert.True((await client.WriteAsync(new("y", "Y377", PlcDataType.Bool), true)).IsSuccess);
        Assert.Equal(256, (await client.ReadAsync<bool[]>(new("m", "M0", PlcDataType.Bool, 256))).GetValueOrThrow().Length);
    }

    [Fact]
    public async Task Rejects_misalignment_and_oversized_writes_locally()
    {
        await using var client = OpenClient(1);
        foreach (var address in new[] { "X8", "M7680", "Y400", "X1", "W0", "ZR1", "B0", "L0" })
            Assert.Equal(PlcErrorKind.Address, (await client.ReadAsync<ushort>(new("x", address, PlcDataType.UInt16))).Error?.Kind);
        Assert.Equal(PlcErrorKind.Capacity, (await client.WriteAsync(new("y", "Y0", PlcDataType.Bool, 161), new bool[161])).Error?.Kind);
        Assert.Equal(PlcErrorKind.Capacity, (await client.WriteAsync(new("m", "M0", PlcDataType.UInt16, 11), new ushort[11])).Error?.Kind);
        Assert.Equal(PlcErrorKind.Capacity, (await client.WriteAsync(new("r", "R0", PlcDataType.Int16, 65), new short[65])).Error?.Kind);
    }

    [Theory]
    [InlineData("815B 1201")]
    [InlineData("815B 0100")]
    [InlineData("8000 0100")]
    public async Task Malformed_1E_terminates_session(string response)
    {
        await using var peer = new TcpPeer(Script(("01FF0A00 64000000 2044 0100", response)));
        await using var client = OpenClient(peer.Port);
        await client.ConnectAsync();
        Assert.Equal(PlcErrorKind.Frame, (await client.ReadAsync<ushort>(new("d", "D100", PlcDataType.UInt16))).Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }
}
