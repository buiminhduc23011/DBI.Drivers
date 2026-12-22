using DBI.Drivers.Core;
using DBI.Drivers.Modbus.Profiles;
using DBI.Drivers.Modbus.Server;
using DBI.Drivers.Tests.Contract;
using static DBI.Drivers.Tests.Contract.ModbusAsciiContract;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public class DeltaProfileLoopbackTests
{
    [Theory]
    [InlineData(ModbusSerialMode.Rtu)]
    [InlineData(ModbusSerialMode.Ascii)]
    public async Task Eh_serial_typed_read_write_and_octal_io(ModbusSerialMode mode)
    {
        string Frame(string rtu, string ascii) => mode == ModbusSerialMode.Rtu ? rtu : Line(ascii);
        await using var peer = new TcpPeer(Script(
            (Frame("0102040800013938", ":010204080001F0"), Frame("010201016048", ":01020101FB")),
            (Frame("010310000002C0CB", ":010310000002EA"), Frame("0103045678123466D5", ":01030456781234E4")),
            (Frame("0110100000020456781234A289", ":0110100000020456781234C5"), Frame("0110100000024508", ":011010000002DD")),
            (Frame("010F050800020101FEC3", ":010F050800020101DF"), Frame("010F050800025504", ":010F05080002E1"))));
        await using var client = new ModbusSerialClient(OmronHostLinkContract.SimulatedSerial(new("127.0.0.1", peer.Port)),
            1, new DeltaModbusProfile(DeltaModel.DvpEh), mode, 9600);
        await client.ConnectAsync();
        Assert.True((await client.ReadAsync<bool>(new("x", "X10", PlcDataType.Bool))).GetValueOrThrow());
        var d = new PlcTagRequest("d", "D0", PlcDataType.Int32);
        Assert.Equal(0x12345678, (await client.ReadAsync<int>(d)).GetValueOrThrow());
        Assert.True((await client.WriteAsync(d, 0x12345678)).IsSuccess);
        Assert.True((await client.WriteAsync(new("y", "Y10", PlcDataType.Bool, 2), new[] { true, false })).IsSuccess);
    }

    [Theory]
    [InlineData(DeltaModel.As228TA)]
    [InlineData(DeltaModel.AhCpu500En)]
    [InlineData(DeltaModel.AhCpu510En)]
    [InlineData(DeltaModel.AhCpu520En)]
    [InlineData(DeltaModel.AhCpu530En)]
    public async Task Tcp_words_coils_and_read_only_rules(DeltaModel model)
    {
        await using var peer = new TcpPeer(Script(
            ("00010000000601 0260100001", "00010000000401 020101"),
            ("00020000000601 0480010001", "00020000000501 0402A501"),
            ("00030000000601 05A010FF00", "00030000000601 05A010FF00"),
            ("00040000000B01 10000200020456781234", "00040000000601 1000020002"),
            ("00050000000601 0300020002", "00050000000701 030456781234")));
        await using var client = new ModbusTcpClient(new("127.0.0.1", peer.Port), 1, new DeltaModbusProfile(model));
        await client.ConnectAsync();
        var x = new PlcTagRequest("x", "X1.0", PlcDataType.Bool);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(x, true)).Outcome);
        Assert.True((await client.ReadAsync<bool>(x)).GetValueOrThrow());
        Assert.Equal(0xa501, (await client.ReadAsync<ushort>(new("w", "X1", PlcDataType.UInt16))).GetValueOrThrow());
        Assert.True((await client.WriteAsync(x with { Address = "Y1.0" }, true)).IsSuccess);
        var data = new PlcTagRequest("d", "D2", PlcDataType.UInt32);
        Assert.True((await client.WriteAsync(data, 0x12345678u)).IsSuccess);
        Assert.Equal(0x12345678u, (await client.ReadAsync<uint>(data)).GetValueOrThrow());
    }

    [Fact]
    public async Task Eh_gateway_respects_pdu_and_bank_boundaries()
    {
        var store = new ModbusStore(65536, 0, 65536);
        store.TryWrite(ModbusTable.HoldingRegisters, 0x1fff, [8]);
        store.TryWrite(ModbusTable.HoldingRegisters, 0x9000, [9]);
        await using var server = new ModbusTcpServer(store);
        await server.StartAsync();
        await using var client = new ModbusTcpClient(new("127.0.0.1", server.LocalEndpoint!.Port), 1,
            new DeltaModbusProfile(DeltaModel.DvpEh), new() { TrafficCapacity = 64 });
        await client.ConnectAsync();
        var tag = new PlcTagRequest("d", "D0", PlcDataType.UInt16, 19);
        var result = await client.ReadManyAsync([tag, new("left", "D4095", PlcDataType.UInt16),
            new("right", "D4096", PlcDataType.UInt16), new("bad", "D4095", PlcDataType.UInt32),
            new("m", "M0", PlcDataType.Bool, 256)]);
        Assert.Equal((ushort)8, result.Results[1].Value);
        Assert.Equal((ushort)9, result.Results[2].Value);
        Assert.Equal(PlcErrorKind.Address, result.Results[3].Error?.Kind);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(tag with { Count = 17 }, new ushort[17])).Outcome);
        Assert.True((await client.WriteAsync(tag with { Count = 16 }, new ushort[16])).IsSuccess);
        int count = 0;
        while (client.Traffic!.TryRead(out var e)) if (e.Direction == TrafficDirection.Transmit) count++;
        Assert.Equal(7, count); // 18+1, two banks, 255+1 bits, one write.
    }
}
