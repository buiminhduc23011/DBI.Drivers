using DBI.Drivers.Core;
using DBI.Drivers.McProtocol;
using DBI.Drivers.Mitsubishi;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public class ModularMcTests
{
    [Theory]
    [InlineData(MitsubishiModel.Q03UdvCpuQj71E71, "D13311", "FF3300A8", "D13312")]
    [InlineData(MitsubishiModel.L02CpuLj71E71, "D12287", "FF2F00A8", "D12288")]
    [InlineData(MitsubishiModel.R04CpuRj71En71, "D18431", "FF4700A8", "D18432")]
    [InlineData(MitsubishiModel.Q03UdvCpuQj71E71, "ZR17FFF", "FF7F01B0", "ZR18000")]
    [InlineData(MitsubishiModel.L02CpuLj71E71, "ZRFFFF", "FFFF00B0", "ZR10000")]
    [InlineData(MitsubishiModel.R04CpuRj71En71, "W1FFF", "FF1F00B4", "ZR0")]
    public async Task Module_allocations_and_binary_3E(MitsubishiModel model, string address, string code, string outside)
    {
        await using var peer = new TcpPeer(Script(
            ("500000FFFF0300 0C00 0A00 01040000 " + code + " 0100", "D00000FFFF0300 0400 0000 0100"),
            ("500000FFFF0300 0E00 0A00 01140000 " + code + " 0100 0200", "D00000FFFF0300 0200 0000")));
        await using var client = new MitsubishiClient(new(new("127.0.0.1", peer.Port)) { Model = model });
        await client.ConnectAsync();
        var tag = new PlcTagRequest("v", address, PlcDataType.UInt16);
        Assert.Equal(PlcErrorKind.Address, (await client.ReadAsync<ushort>(tag with { Address = outside })).Error?.Kind);
        Assert.Equal(1, (await client.ReadAsync<ushort>(tag)).GetValueOrThrow());
        Assert.True((await client.WriteAsync(tag, (ushort)2)).IsSuccess);
    }

    [Theory]
    [InlineData(MitsubishiModel.Q03UdvCpuQj71E71)]
    [InlineData(MitsubishiModel.L02CpuLj71E71)]
    [InlineData(MitsubishiModel.R04CpuRj71En71)]
    public async Task Four_E_sequence_matched_before_route_and_data(MitsubishiModel model)
    {
        await using var peer = new TcpPeer(Script(
            ("5400 0100 0000 00FFFF0300 0C00 0A00 01040100 1000009C 0100", "D400 0100 0000 00FFFF0300 0300 0000 10"),
            ("5400 0200 0000 00FFFF0300 0D00 0A00 01140100 1000009D 0100 10", "D400 0200 0000 00FFFF0300 0200 0000"),
            ("5400 0300 0000 00FFFF0300 0C00 0A00 01040100 1000009C 0100", "D400 0100 0000 00FFFF0300 0300 0000 00")));
        await using var client = new MitsubishiClient(new(new("127.0.0.1", peer.Port)) { Model = model, Frame = McFrame.Binary4E });
        await client.ConnectAsync();
        var input = new PlcTagRequest("input", "X10", PlcDataType.Bool);
        Assert.True((await client.ReadAsync<bool>(input)).GetValueOrThrow());
        Assert.True((await client.WriteAsync(input with { Address = "Y10" }, true)).IsSuccess);
        Assert.Equal(PlcErrorKind.Frame, (await client.ReadAsync<bool>(input)).Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    [Theory]
    [InlineData("D400 0100 0100")]
    [InlineData("D000 0100 0000")]
    [InlineData("D400 0001 0000")]
    public async Task Invalid_four_E_prefix(string prefix)
    {
        await using var peer = new TcpPeer(Script(("540001000000 00FFFF0300 0C00 0000 01040000 000000A8 0100", prefix)));
        await using var client = new McProtocolClient(new(new("127.0.0.1", peer.Port)) { Frame = McFrame.Binary4E });
        await client.ConnectAsync();
        Assert.Equal(PlcErrorKind.Frame, (await Assert.ThrowsAsync<PlcException>(() => client.ReadAsync(new(0xa8, 0), false, 1))).Error.Kind);
    }

    [Fact]
    public void Disallow_model_frame_cross_product()
    {
        var options = new MitsubishiOptions(new("127.0.0.1", 1));
        Assert.Throws<ArgumentException>(() => new MitsubishiClient(options with { Frame = McFrame.Binary4E }));
        Assert.Throws<ArgumentException>(() => new MitsubishiClient(options with { Model = MitsubishiModel.Fx3UEnetAdp, Frame = McFrame.Binary3E }));
    }
}
