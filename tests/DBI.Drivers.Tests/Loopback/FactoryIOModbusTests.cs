using DBI.Drivers.Core;
using DBI.Drivers.FactoryIO.Modbus;
using DBI.Drivers.Modbus.Profiles;
using DBI.Drivers.Modbus.Server;
using DBI.Drivers.Modbus.TCP;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public class FactoryIOModbusTests
{
    static readonly FactoryIOMapping Server = new(
        new(ModbusArea.DiscreteInput, 10, 256), new(ModbusArea.Coil, 20, 256),
        new(ModbusArea.InputRegister, 30, 64), new(ModbusArea.HoldingRegister, 40, 64), 100);
    static readonly FactoryIOMapping Client = new(
        new(ModbusArea.Coil, 10, 8), new(ModbusArea.DiscreteInput, 20, 8),
        new(ModbusArea.HoldingRegister, 30, 4), new(ModbusArea.InputRegister, 40, 4), 100);

    [Fact]
    public async Task Scene_as_server_uses_configured_offset_and_scale_and_preserves_batch_order()
    {
        await using var peer = new TcpPeer(Script(
            ("000100000006 11 02 000A0002", "000100000004 11 020102"),
            ("000200000006 11 04 001E0001", "000200000005 11 0402013A"),
            ("000300000006 11 05 0015FF00", "000300000006 11 05 0015FF00"),
            ("000400000006 11 06 0028FF83", "000400000006 11 06 0028FF83")));
        await using var plc = new ModbusTcpClient(new("127.0.0.1", peer.Port), 17, new FactoryIOModbusProfile(Server));
        await plc.ConnectAsync();
        var read = await plc.ReadManyAsync([new("b", "DI1", PlcDataType.Bool), new("a", "AI0", PlcDataType.UInt16),
            new("b", "DI1", PlcDataType.Bool), new("first", "DI0", PlcDataType.Bool)]);
        Assert.Equal(new object[] { true, (ushort)314, true, false }, read.Results.Select(r => r.GetValueOrThrow()));
        Assert.Equal(3.14m, Server.DecodeReal((ushort)read.Results[1].Value!));
        Assert.True((await plc.WriteAsync(new("b", "DO1", PlcDataType.Bool), true)).IsSuccess);
        Assert.True((await plc.WriteAsync(new("s", "AO0", PlcDataType.UInt16), Server.EncodeReal(-1.25m))).IsSuccess);
        Assert.Equal(-1.25m, Server.DecodeReal(0xff83));
    }

    [Fact]
    public async Task Scene_as_client_reads_output_tables_and_sends_sensor_values_only()
    {
        var image = new FactoryIOProcessImage(Client);
        Assert.All(image.Snapshot().DigitalInputs, value => Assert.Null(value));
        image.SetDigitalOutput(1, true);
        image.SetRegisterOutput(0, 250);
        await using var server = new ModbusTcpServer(image, new() { UnitId = 17 });
        await server.StartAsync();
        using var scene = new ModbusTCPMaster("127.0.0.1", server.LocalEndpoint!.Port);
        scene.Connect();
        scene.WriteMultipleCoils(17, 10, [true, false]);
        scene.WriteSingleRegister(17, 30, 314);
        Assert.Equal(new[] { false, true }, scene.ReadDiscreteInputs(17, 20, 2));
        Assert.Equal(2.5m, Client.DecodeReal(scene.ReadInputRegisters(17, 40, 1)[0]));
        var snapshot = image.Snapshot();
        Assert.True(snapshot.DigitalInputs[0]);
        Assert.False(snapshot.DigitalInputs[1]);
        Assert.Null(snapshot.DigitalInputs[2]);
        Assert.Equal((ushort)314, snapshot.RegisterInputs[0]);
        Assert.Null(snapshot.RegisterInputs[1]);
        snapshot.DigitalOutputs[1] = false;
        image.InvalidateInputs();
        Assert.True(image.Snapshot().DigitalOutputs[1]);
        Assert.All(image.Snapshot().RegisterInputs, value => Assert.Null(value));
        var pdu = new ModbusRequestProcessor(image);
        Assert.Equal(Hex("8502"), pdu.Process(Hex("050014FF00")));
        Assert.Equal(Hex("8602"), pdu.Process(Hex("0600280001")));
        Assert.Equal(Hex("8102"), pdu.Process(Hex("01000A0001")));
        Assert.Equal(Hex("8402"), pdu.Process(Hex("04002B0002")));
    }

    [Fact]
    public async Task Sensor_windows_cannot_be_written_even_if_configured_as_coils_or_holding_registers()
    {
        var mapping = Client with { DigitalOutputs = new(ModbusArea.Coil, 18, 8),
            RegisterOutputs = new(ModbusArea.HoldingRegister, 34, 4) };
        await using var peer = new TcpPeer(Script(
            ("000100000006 01 0100110001", "000100000004 01 010101"),
            ("000200000006 01 0100120001", "000200000004 01 010100")));
        await using var plc = new ModbusTcpClient(new("127.0.0.1", peer.Port), 1, new FactoryIOModbusProfile(mapping));
        await plc.ConnectAsync();
        Assert.Equal(PlcWriteOutcome.NotSent, (await plc.WriteAsync(new("b", "DI0", PlcDataType.Bool), true)).Outcome);
        Assert.Equal(PlcWriteOutcome.NotSent, (await plc.WriteAsync(new("a", "AI0", PlcDataType.UInt16), (ushort)100)).Outcome);
        Assert.False((await plc.ReadAsync<uint>(new("x", "AI0", PlcDataType.UInt32))).IsGood);
        Assert.False((await plc.ReadAsync<short[]>(new("x", "AO3", PlcDataType.Int16, 2))).IsGood);
        var batch = await plc.ReadManyAsync([new("x", "DI7", PlcDataType.Bool), new("y", "DO0", PlcDataType.Bool)]);
        Assert.Equal(new object[] { true, false }, batch.Results.Select(r => r.GetValueOrThrow()));
    }

    [Theory]
    [InlineData(-1, 2)]
    [InlineData(65535, 2)]
    [InlineData(0, 257)]
    [InlineData(0, -1)]
    public void Window_limits_are_checked(int address, int count)
        => Assert.Throws<ArgumentOutOfRangeException>(() =>
            new FactoryIOModbusProfile(Server with { DigitalInputs = new(ModbusArea.Coil, address, count) }));

    [Fact]
    public void Profile_requires_valid_role_non_overlapping_tables_and_explicit_quantization()
    {
        Assert.Throws<ArgumentException>(() => new FactoryIOProcessImage(Server));
        Assert.Throws<ArgumentException>(() => new FactoryIOProcessImage(Client with { DigitalOutputs = new(ModbusArea.Coil, 12, 4) }));
        Assert.Throws<ArgumentException>(() => new FactoryIOModbusProfile(Server with { DigitalInputs = new(ModbusArea.InputRegister, 0, 1) }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FactoryIOModbusProfile(Server with { Scale = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FactoryIOModbusProfile(Server with { RegisterInputs = new(ModbusArea.InputRegister, 0, 65) }));
        Assert.Throws<ArgumentException>(() => Server.EncodeReal(1.123m));
        Assert.Throws<OverflowException>(() => Server.EncodeReal(327.68m));
        Assert.Equal(0x8000, Server.EncodeReal(-327.68m));
        var unsigned = Server with { SignedRegisters = false };
        Assert.Equal(655.35m, unsigned.DecodeReal(0xffff));
        Assert.Throws<OverflowException>(() => unsigned.EncodeReal(-1));
    }
}
