using DBI.Drivers.Core;
using DBI.Drivers.Modbus.Profiles;
using static DBI.Drivers.Tests.Loopback.TcpPeer;
using static DBI.Drivers.Modbus.Profiles.FujiSphEthernet;

namespace DBI.Drivers.Tests.Loopback;

public sealed class FujiSphTests
{
    static FujiSphModbusProfile Profile(FujiSphEthernet module = Np1LEt1) => new(module, 7, WordOrder.HighFirst,
        new("Data", ModbusArea.HoldingRegister, 100, 2, true),
        new("Sensor", ModbusArea.HoldingRegister, 102, 4),
        new("Run", ModbusArea.Coil, 33, 12, true),
        new("Ready", ModbusArea.DiscreteInput, 33, 1),
        new("Analog", ModbusArea.InputRegister, 65535, 1));

    [Fact]
    public void Table_definition_and_port_arithmetic_checked_before_io()
    {
        Assert.Equal(502, FujiSphModbusProfile.SlavePort(500, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => FujiSphModbusProfile.SlavePort(65280, 256));
        Assert.Throws<ArgumentOutOfRangeException>(() => FujiSphModbusProfile.SlavePort(65281, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => FujiSphModbusProfile.SlavePort(0, 0));
        var a = new FujiSphWindow("first", ModbusArea.HoldingRegister, 8, 8);
        foreach (var invalid in new[] { a with { First = 0 }, a with { First = 15, Name = "second" },
            a with { First = 65535 }, a with { First = 20, Name = "a[b" }, a with { Count = 0 },
            a with { Writable = true, Table = ModbusArea.InputRegister, Name = "read" } })
            Assert.Throws<ArgumentException>(() => new FujiSphModbusProfile(Sph2000E, 7, WordOrder.LowFirst, a, invalid));
        Assert.Throws<ArgumentException>(() => new FujiSphModbusProfile(Np1LEt1, 7, WordOrder.Device, a));
        Assert.Throws<ArgumentException>(() => new FujiSphModbusProfile(Np1LEt1, 7, WordOrder.LowFirst));
        Assert.Throws<ArgumentException>(() => new ModbusTcpClient(new("127.0.0.1", 502), 8, Profile()));
        Assert.Throws<ArgumentException>(() => new ModbusSerialClient(new(_ => throw new InvalidOperationException()),
            7, Profile(), ModbusSerialMode.Rtu, 9600));
    }

    [Theory]
    [InlineData("Data[2]")]
    [InlineData("Data[-1]")]
    [InlineData("Data[+1]")]
    [InlineData("Data[0] ")]
    [InlineData("Data[]")]
    [InlineData("Data[000000]")]
    [InlineData("Data[0][0]")]
    [InlineData("Run[0]")]
    [InlineData("%MW100")]
    [InlineData("HR100")]
    public async Task Only_declared_table_ranges_and_units(string name)
    {
        await using var client = new ModbusTcpClient(new("127.0.0.1", 502), 7, Profile());
        Assert.Equal(PlcErrorKind.Address, (await client.ReadAsync<ushort>(new("x", name, PlcDataType.UInt16))).Error?.Kind);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(new("r", "Sensor[0]", PlcDataType.UInt16), (ushort)9)).Outcome);
        Assert.Equal(PlcErrorKind.Address, (await client.ReadAsync<uint>(new("w", "Data[1]", PlcDataType.UInt32))).Error?.Kind);
    }

    [Theory]
    [InlineData(Np1LEt1)]
    [InlineData(Sph2000E)]
    [InlineData(Sph3000E)]
    public async Task Station_and_independent_application_tables(FujiSphEthernet module)
    {
        await using var peer = new TcpPeer(Script(
            ("0001 0000 000B 07 10006400020441480000", "0001 0000 0006 07 1000640002"),
            ("0002 0000 0006 07 050021FF00", "0002 0000 0006 07 050021FF00"),
            ("0003 0000 0009 07 0F00210009020101", "0003 0000 0006 07 0F00210009"),
            ("0004 0000 0006 07 0300640002", "0004 0000 0007 07 030441480000"),
            ("0005 0000 0006 07 0300660001", "0005 0000 0003 07 8302"),
            ("0006 0000 0006 07 0100210009", "0006 0000 0005 07 01020101"),
            ("0007 0000 0006 07 0200210001", "0007 0000 0004 07 020100"),
            ("0008 0000 0006 07 04FFFF0001", "0008 0000 0005 07 0402ABCD")));
        await using var client = new ModbusTcpClient(new("127.0.0.1", peer.Port), 7, Profile(module));
        await client.ConnectAsync();
        var speed = new PlcTagRequest("speed", "Data[0]", PlcDataType.Float32);
        Assert.True((await client.WriteAsync(speed, 12.5f)).IsSuccess);
        Assert.True((await client.WriteAsync(new("on", "Run[0]", PlcDataType.Bool), true)).IsSuccess);
        var run = new PlcTagRequest("run", "Run[0]", PlcDataType.Bool, 9);
        bool[] data = [true, false, false, false, false, false, false, false, true];
        Assert.True((await client.WriteAsync(run, data)).IsSuccess);
        var result = (await client.ReadManyAsync([speed, new("msw", "DATA[0]", PlcDataType.UInt16),
            new("r", "Sensor[0]", PlcDataType.UInt16), run, new("ready", "Ready[0]", PlcDataType.Bool),
            new("a", "Analog[0]", PlcDataType.UInt16)])).Results;
        Assert.Equal(12.5f, result[0].GetValueOrThrow());
        Assert.Equal((ushort)0x4148, result[1].GetValueOrThrow());
        Assert.Equal(2u, result[2].Error?.NativeCode);
        Assert.Equal(data, (bool[])result[3].GetValueOrThrow());
        Assert.False((bool)result[4].GetValueOrThrow());
        Assert.Equal((ushort)0xABCD, result[5].GetValueOrThrow());
    }

    [Fact]
    public async Task Slave_limits_and_split_at_125_registers()
    {
        var profile = new FujiSphModbusProfile(Np1LEt1, 7, WordOrder.LowFirst,
            new FujiSphWindow("Buffer", ModbusArea.HoldingRegister, 1000, 126, true));
        await using var peer = new TcpPeer(Script(
            ("0001 0000 0006 07 0303E8007D", "0001 0000 00FD 07 03FA" + new string('0', 500)),
            ("0002 0000 0006 07 0304650001", "0002 0000 0005 07 0302FFFF")));
        await using var client = new ModbusTcpClient(new("127.0.0.1", peer.Port), 7, profile);
        await client.ConnectAsync();
        var tag = new PlcTagRequest("b", "Buffer[0]", PlcDataType.UInt16, 126);
        var write = await client.WriteAsync(tag with { Count = 124 }, new ushort[124]);
        Assert.Equal(PlcErrorKind.Capacity, write.Error?.Kind);
        Assert.Equal(PlcWriteOutcome.NotSent, write.Outcome);
        var values = (await client.ReadAsync<ushort[]>(tag)).GetValueOrThrow();
        Assert.Equal(0, values[124]);
        Assert.Equal(65535, values[125]);
    }
}
