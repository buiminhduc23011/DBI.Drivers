using DBI.Drivers.Core;
using DBI.Drivers.Modbus.Profiles;
using DBI.Drivers.Modbus.Server;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public class ModbusProfileTests
{
    static ModbusTcpClient Create(int port, PlcSessionServices? services = null) =>
        new(new("127.0.0.1", port), 17, new ModbusPduProfile(WordOrder.HighFirst), services);

    [Theory]
    [InlineData("0002 0000 0005 11 03020001")]
    [InlineData("0001 0001 0005 11 03020001")]
    [InlineData("0001 0000 0005 12 03020001")]
    [InlineData("0001 0000 0005 11 04020001")]
    [InlineData("0001 0000 0005 11 03010001")]
    [InlineData("0001 0000 0004 11 830201")]
    [InlineData("0001 0000 0003 11 8300")]
    [InlineData("0001 0000 0001 11")]
    [InlineData("0001 0000 FFFF 11")]
    public async Task Incorrect_mbap_or_pdu_drops_connection(string bad)
    {
        await using var peer = new TcpPeer(Script(("0001000000061103006B0001", bad)));
        await using var client = Create(peer.Port);
        await client.ConnectAsync();
        var read = await client.ReadAsync<ushort>(new("n", "HR107", PlcDataType.UInt16));
        Assert.Equal(PlcErrorKind.Frame, read.Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    [Fact]
    public async Task Multiple_coils_vector_padding_and_write_echo_are_validated()
    {
        await using var peer = new TcpPeer(
            Script(("00010000000911 0F0013000A02CD01", "00010000000611 0F0013000A"),
                ("00020000000611 010013000A", "00020000000511 0102CDFD")),
            Script(("00030000000611 050013FF00", "00030000000611 050014FF00")));
        await using var client = Create(peer.Port);
        await client.ConnectAsync();
        var tag = new PlcTagRequest("c", "CO19", PlcDataType.Bool, 10);
        Assert.True((await client.WriteAsync(tag, new[] { true, false, true, true, false, false, true, true, true, false })).IsSuccess);
        Assert.Equal(PlcErrorKind.Frame, (await client.ReadAsync<bool[]>(tag)).Error?.Kind);
        await client.ConnectAsync();
        Assert.Equal(PlcWriteOutcome.Unknown, (await client.WriteAsync(tag with { Count = 1 }, true)).Outcome);
    }

    [Fact]
    public async Task All_tables_split_read_order_and_permission_checks()
    {
        var store = new ModbusStore();
        Assert.True(store.TryWrite(ModbusTable.DiscreteInputs, 1, [1]));
        Assert.True(store.TryWrite(ModbusTable.InputRegisters, 3, [0xffff]));
        await using var server = new ModbusTcpServer(store, new() { UnitId = 17 });
        await server.StartAsync();
        await using var client = Create(server.LocalEndpoint!.Port, new() { TrafficCapacity = 64 });
        await client.ConnectAsync();
        var one = new PlcTagRequest("d", "DI1", PlcDataType.Bool);
        var two = new PlcTagRequest("i", "IR3", PlcDataType.Int16);
        var hr = new PlcTagRequest("hr", "HR124", PlcDataType.UInt32);
        Assert.True((await client.WriteAsync(hr, 0x12345678u)).IsSuccess);
        var read = await client.ReadManyAsync([one, two, new("wide", "HR0", PlcDataType.UInt16, 126), hr, hr with
        {
            WordOrder = WordOrder.LowFirst
        }]);
        Assert.True(read.IsGood);
        Assert.Equal(true, read.Results[0].Value);
        Assert.Equal((short)-1, read.Results[1].Value);
        Assert.Equal(0x12345678u, read.Results[3].Value);
        Assert.Equal(0x56781234u, read.Results[4].Value);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(one, true)).Outcome);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(two, (short)12)).Outcome);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(hr with { Count = 62 }, new uint[62])).Outcome);
        Assert.False((await client.ReadAsync<uint>(hr with { Address = "HR65535" })).IsGood);
        Assert.False((await client.ReadAsync<uint>(hr with { Address = "CO1" })).IsGood);
        int sent = 0;
        while (client.Traffic!.TryRead(out var item)) if (item.Direction == TrafficDirection.Transmit) sent++;
        Assert.Equal(5, sent);
    }
}
