using DBI.Drivers.Core;
using DBI.Drivers.Modbus.Profiles;
using static DBI.Drivers.Modbus.Profiles.ModbusArea;
using static DBI.Drivers.Modbus.Profiles.SamkoonModel;
using static DBI.Drivers.Modbus.Profiles.XinjeModel;
using static DBI.Drivers.Tests.Contract.ModbusAsciiContract;
using static DBI.Drivers.Tests.Contract.OmronHostLinkContract;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public sealed class SamkoonXinjeTests
{
    [Theory]
    [InlineData(FGs16MR, "x077", DiscreteInput, 63)]
    [InlineData(FGs16MT, "Y10", Coil, 10008)]
    [InlineData(FGs32MT, "Y177", Coil, 10127)]
    [InlineData(FAs32MtAcE, "M8191", Coil, 38191)]
    [InlineData(FGs32MT, "S999", Coil, 50999)]
    [InlineData(FGs32MT, "C255", Coil, 60767)]
    [InlineData(FGs32MT, "T0", Coil, 60768)]
    [InlineData(FGs32MT, "AI31", HoldingRegister, 20031)]
    [InlineData(FGs32MT, "AO0", HoldingRegister, 20512)]
    [InlineData(FGs32MT, "D8191", HoldingRegister, 48191)]
    [InlineData(FGs32MT, "TV255", HoldingRegister, 60511)]
    [InlineData(FGs32MT, "CV199", HoldingRegister, 60199)]
    [InlineData(FGs32MT, "CV255", HoldingRegister, 61134)]
    [InlineData(XD3, "M7999", Coil, 7999)]
    [InlineData(XD3, "Y10", Coil, 0x6008)]
    [InlineData(XD3E, "X11177", Coil, 0x537f)]
    [InlineData(XD5, "Y11777", Coil, 0x64ff)]
    [InlineData(XD3, "s1023", Coil, 0x73ff)]
    [InlineData(XD5E, "SM4095", Coil, 0x9fff)]
    [InlineData(XD3E, "T575", Coil, 0xa23f)]
    [InlineData(XD5E, "C4095", Coil, 0xbfff)]
    [InlineData(XD3, "HM959", Coil, 0xc4bf)]
    [InlineData(XD5, "D20479", HoldingRegister, 0x4fff)]
    [InlineData(XD3E, "ID10999", HoldingRegister, 0x54e7)]
    [InlineData(XD5E, "QD11599", HoldingRegister, 0x673f)]
    [InlineData(XD3, "SD2047", HoldingRegister, 0x77ff)]
    [InlineData(XD3, "TD575", HoldingRegister, 0x823f)]
    [InlineData(XD5, "CD4095", HoldingRegister, 0x9fff)]
    [InlineData(XD3E, "HD999", HoldingRegister, 0xa467)]
    [InlineData(XD5E, "HSD1023", HoldingRegister, 0xbc7f)]
    [InlineData(XD5E, "FD8191", HoldingRegister, 0xe4bf)]
    public void Maps_device_ranges(object model, string name, ModbusArea table, int address)
    {
        var type = name == "CV255" ? PlcDataType.UInt32 :
            table == HoldingRegister ? PlcDataType.UInt16 : PlcDataType.Bool;
        var point = Profile(model).Resolve(new("tag", name, type), type == PlcDataType.UInt32 ? 2 : 1, false);
        Assert.Equal(table, point.Area);
        Assert.Equal(address, point.Address);
    }

    static IModbusProfile Profile(object model) => model is XinjeModel x
        ? new XinjeModbusProfile(x) : new SamkoonModbusProfile((SamkoonModel)model);

    [Theory]
    [InlineData(FGs16MT, "X100", PlcDataType.Bool)]
    [InlineData(FGs16MR, "Y77", PlcDataType.Bool, 2)]
    [InlineData(FGs32MT, "X8", PlcDataType.Bool)]
    [InlineData(FGs32MT, "M7999", PlcDataType.Bool, 2)]
    [InlineData(FGs32MT, "D7999", PlcDataType.Int32, 2)]
    [InlineData(FGs32MT, "D8192", PlcDataType.UInt16)]
    [InlineData(FGs32MT, "AI0", PlcDataType.UInt16, 1, true)]
    [InlineData(FAs32MtAcE, "M8000", PlcDataType.Bool, 1, true)]
    [InlineData(FGs32MT, "CV199", PlcDataType.UInt16, 2)]
    [InlineData(FGs32MT, "CV200", PlcDataType.UInt16)]
    [InlineData(FGs32MT, "CV255", PlcDataType.UInt32, 4)]
    [InlineData(FGs32MT, "CV200", PlcDataType.Int32, 2, true)]
    [InlineData(XD3, "X100", PlcDataType.Bool)]
    [InlineData(XD3, "X11200", PlcDataType.Bool)]
    [InlineData(XD5E, "Y10077", PlcDataType.Bool, 2)]
    [InlineData(XD5, "X18", PlcDataType.Bool)]
    [InlineData(XD3E, "ID10000", PlcDataType.UInt16, 1, true)]
    [InlineData(XD3E, "QD10999", PlcDataType.UInt16, 2)]
    [InlineData(XD3, "D7999", PlcDataType.UInt32, 2)]
    [InlineData(XD5E, "D20480", PlcDataType.UInt16)]
    [InlineData(XD5, "M0", PlcDataType.UInt16)]
    [InlineData(XD3E, "SD0", PlcDataType.UInt16, 1, true)]
    [InlineData(XD5, "FD0", PlcDataType.UInt16, 1, true)]
    [InlineData(XD5, "D0", PlcDataType.Bool)]
    [InlineData(XD5, "D0", PlcDataType.UInt16, 0)]
    [InlineData(XD5, "D-1", PlcDataType.UInt16)]
    public void Invalid_device_or_access(object model, string name, PlcDataType type, int units = 1, bool write = false)
    {
        var profile = Profile(model);
        var error = Assert.Throws<PlcException>(() => profile.Resolve(new("tag", name, type), units, write));
        Assert.Equal(PlcErrorKind.Address, error.Error.Kind);
    }

    [Fact]
    public async Task Samkoon_rtu_uses_decimal_offsets_and_two_words_per_high_counter()
    {
        await using var peer = new TcpPeer(Script(
            ("0102000800013808", "010201016048"),
            ("01052718FF000689", "01052718FF000689"),
            ("01109CA4000204567812349DC4", "01109CA400022E7B"),
            ("0103EE62000250FD", "0103045678123466D5")));
        await using var client = new ModbusSerialClient(SimulatedSerial(new("127.0.0.1", peer.Port)),
            1, new SamkoonModbusProfile(FGs16MT), ModbusSerialMode.Rtu, 9600);
        await client.ConnectAsync();
        var x = new PlcTagRequest("input", "X10", PlcDataType.Bool);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(x, true)).Outcome);
        Assert.True((await client.ReadAsync<bool>(x)).GetValueOrThrow());
        Assert.True((await client.WriteAsync(new("y", "Y10", PlcDataType.Bool), true)).IsSuccess);
        Assert.True((await client.WriteAsync(new("d", "D100", PlcDataType.UInt32), 0x12345678u)).IsSuccess);
        var cv = new PlcTagRequest("count", "CV201", PlcDataType.UInt32);
        Assert.Equal(0x12345678u, (await client.ReadAsync<uint>(cv)).GetValueOrThrow());
    }

    [Theory]
    [InlineData(ModbusSerialMode.Ascii)]
    [InlineData(ModbusSerialMode.Rtu)]
    public async Task Xinje_serial_reads_X_as_coil_and_writes_D2(ModbusSerialMode mode)
    {
        string Frame(string rtu, string ascii) => mode == ModbusSerialMode.Rtu ? rtu : Line(ascii);
        string write = Frame("010600021388255C", ":0106000213885C");
        await using var peer = new TcpPeer(Script(
            (Frame("0101500800016D08", ":010150080001A5"), Frame("010101019048", ":01010101FC")),
            (write, write)));
        await using var client = new ModbusSerialClient(SimulatedSerial(new("127.0.0.1", peer.Port)),
            1, new XinjeModbusProfile(XD3), mode, 9600);
        Assert.Equal(TimeSpan.FromMilliseconds(mode == ModbusSerialMode.Rtu ? 10 : 0), client.InterFrame);
        await client.ConnectAsync();
        var x = new PlcTagRequest("input", "X10", PlcDataType.Bool);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(x, true)).Outcome);
        Assert.True((await client.ReadAsync<bool>(x)).GetValueOrThrow());
        Assert.True((await client.WriteAsync(new("d", "D2", PlcDataType.UInt16), (ushort)5000)).IsSuccess);
    }

    [Theory]
    [InlineData(FAs32MtAcE, "7530", "9C40")]
    [InlineData(XD3E, "0000", "0000")]
    [InlineData(XD5E, "0000", "0000")]
    public async Task Tcp_reads_two_words_and_writes_coil(object model, string coil, string register)
    {
        await using var peer = new TcpPeer(Script(
            ($"00010000000601 03{register}0002", "00010000000701 030456781234"),
            ($"00020000000601 05{coil}FF00", $"00020000000601 05{coil}FF00")));
        await using var client = new ModbusTcpClient(new("127.0.0.1", peer.Port), 1, Profile(model));
        await client.ConnectAsync();
        var d = new PlcTagRequest("value", "D0", PlcDataType.UInt32);
        Assert.Equal(0x12345678u, (await client.ReadAsync<uint>(d)).GetValueOrThrow());
        Assert.True((await client.WriteAsync(new("m", "M0", PlcDataType.Bool), true)).IsSuccess);
    }

    [Fact]
    public async Task Slow_rtu_keeps_the_longer_standard_gap()
    {
        await using var client = new ModbusSerialClient(SimulatedSerial(new("127.0.0.1", 502)),
            1, new XinjeModbusProfile(XD5), ModbusSerialMode.Rtu, 1200);
        Assert.Equal(TimeSpan.FromMilliseconds(33), client.InterFrame);
    }

    [Fact]
    public void Reject_invalid_transport_and_model()
    {
        var options = new PlcConnectionOptions("127.0.0.1", 502);
        Assert.Throws<ArgumentOutOfRangeException>(() => new SamkoonModbusProfile((SamkoonModel)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => new XinjeModbusProfile((XinjeModel)99));
        Assert.Throws<ArgumentException>(() => new ModbusTcpClient(options, 1, new XinjeModbusProfile(XD5)));
        Assert.Throws<ArgumentException>(() => new ModbusTcpClient(options, 1, new SamkoonModbusProfile(FGs16MR)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ModbusTcpClient(options, 248, new XinjeModbusProfile(XD5E)));
        var samkoon = new SamkoonModbusProfile(FAs32MtAcE);
        Assert.Throws<ArgumentOutOfRangeException>(() => new ModbusTcpClient(options, 128, samkoon));
        Assert.Throws<ArgumentException>(() => new ModbusSerialClient(SimulatedSerial(options),
            1, samkoon, ModbusSerialMode.Ascii, 9600));
    }
}
