using DBI.Drivers.Core;
using DBI.Drivers.Modbus.Profiles;
using static DBI.Drivers.Modbus.Profiles.InovanceModel;
using static DBI.Drivers.Tests.Contract.ModbusAsciiContract;
using static DBI.Drivers.Tests.Contract.OmronHostLinkContract;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public sealed class InovanceTests
{
    [Theory]
    [InlineData(H3U, "X10", true, 0xf808)]
    [InlineData(H3U, "Y0377", true, 0xfcff)]
    [InlineData(H3U, "M8000", true, 0x1f40)]
    [InlineData(H3U, "SM0", true, 0x2400)]
    [InlineData(H3U, "SD1023", false, 0x27ff)]
    [InlineData(H3U, "T511", false, 0xf1ff)]
    [InlineData(H3U, "C255", true, 0xf4ff)]
    [InlineData(H3U, "C199", false, 0xf4c7)]
    [InlineData(H5U, "B32767", true, 0xafff)]
    [InlineData(H5U, "S4095", true, 0xefff)]
    [InlineData(H5U, "X1777", true, 0xfbff)]
    [InlineData(H5U, "Y1777", true, 0xffff)]
    [InlineData(H5U, "D7999", false, 0x1f3f)]
    [InlineData(H5U, "R32767", false, 0xafff)]
    [InlineData(Am600Cpu1608Tp, "%MW65535", false, 65535)]
    [InlineData(Am600Cpu1608Tp, "%QX1023.7", true, 8191)]
    [InlineData(Am610Cpu1608Tp, "QX1.0", true, 8)]
    public void Mapping(InovanceModel model, string name, bool bit, int pdu)
    {
        var profile = new InovanceModbusProfile(model, WordOrder.LowFirst);
        var tag = new PlcTagRequest("point", name, bit ? PlcDataType.Bool : PlcDataType.UInt16);
        var point = profile.Resolve(tag, 1, false);
        Assert.Equal(bit ? ModbusArea.Coil : ModbusArea.HoldingRegister, point.Area);
        Assert.Equal(pdu, point.Address);
    }

    [Theory]
    [InlineData(H3U, "X400", true)]
    [InlineData(H3U, "M7680", true)]
    [InlineData(H3U, "M7679", true, 2)]
    [InlineData(H3U, "Y8", true)]
    [InlineData(H3U, "B1", true)]
    [InlineData(H3U, "C200", false)]
    [InlineData(H3U, "D7999", false, 2)]
    [InlineData(H5U, "D8000", false)]
    [InlineData(H5U, "M8000", true)]
    [InlineData(H5U, "SM0", true)]
    [InlineData(H5U, "W0", false)]
    [InlineData(H5U, "X1800", true)]
    [InlineData(H5U, "Y1777", true, 2)]
    [InlineData(H5U, "B1", false)]
    [InlineData(Am600Cpu1608Tp, "%IX0.0", true)]
    [InlineData(Am600Cpu1608Tp, "QX0.8", true)]
    [InlineData(Am600Cpu1608Tp, "%QX1024.0", true)]
    [InlineData(Am600Cpu1608Tp, "SD0", false)]
    [InlineData(Am610Cpu1608Tp, "%MW65535", false, 2)]
    public void Bad_address(InovanceModel model, string name, bool bit, int length = 1)
    {
        var profile = new InovanceModbusProfile(model, WordOrder.LowFirst);
        var tag = new PlcTagRequest("point", name, bit ? PlcDataType.Bool : PlcDataType.UInt16, length);
        Assert.Equal(PlcErrorKind.Address, Assert.Throws<PlcException>(() => profile.Resolve(tag, length, false)).Error.Kind);
    }

    [Theory]
    [InlineData(H3U, ModbusSerialMode.Rtu)]
    [InlineData(H5U, ModbusSerialMode.Ascii)]
    [InlineData(H5U, ModbusSerialMode.Rtu)]
    public async Task Serial_io_reads_coil_not_discrete_input_and_words_are_low_first(InovanceModel model, ModbusSerialMode mode)
    {
        string Frame(string rtu, string ascii) => mode == ModbusSerialMode.Rtu ? rtu : Line(ascii);
        await using var peer = new TcpPeer(Script(
            (Frame("0101F80800014D68", ":0101F8080001FD"), Frame("010101019048", ":01010101FC")),
            (Frame("010330000002CB0B", ":010330000002CA"), Frame("0103045678123466D5", ":01030456781234E4"))));
        await using var client = new ModbusSerialClient(SimulatedSerial(new("127.0.0.1", peer.Port)),
            1, new InovanceModbusProfile(model), mode, 19200);
        await client.ConnectAsync();
        var x = new PlcTagRequest("input", "X10", PlcDataType.Bool);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(x, true)).Outcome);
        Assert.True((await client.ReadAsync<bool>(x)).GetValueOrThrow());
        var r = new PlcTagRequest("value", "R0", PlcDataType.UInt32);
        Assert.Equal(0x12345678u, (await client.ReadAsync<uint>(r)).GetValueOrThrow());
    }

    [Fact]
    public async Task H3U_C205_through_C208_has_eight_registers_starting_at_F70A()
    {
        await using var peer = new TcpPeer(Script(("0103F70A0008567A", "010310000100020003000400050006000700087298")));
        await using var client = new ModbusSerialClient(SimulatedSerial(new("127.0.0.1", peer.Port)),
            1, new InovanceModbusProfile(H3U), ModbusSerialMode.Rtu, 19200);
        await client.ConnectAsync();
        var c = new PlcTagRequest("array", "C205", PlcDataType.Int32, 4);
        var results = (await client.ReadManyAsync([c, c with { Address = "C208", Count = 1 },
            c with { Address = "C255" }])).Results;
        Assert.Equal(new int[] { 0x20001, 0x40003, 0x60005, 0x80007 }, results[0].GetValueOrThrow());
        Assert.Equal(0x80007, results[1].GetValueOrThrow());
        Assert.Equal(PlcErrorKind.Address, results[2].Error?.Kind);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(c, new int[4])).Outcome);
    }

    [Fact]
    public async Task H3U_read_split_does_not_bridge_system_words_and_protects_system_writes()
    {
        await using var peer = new TcpPeer(Script(
            ("00010000000601 031F400001", "00010000000301 8302"),
            ("00020000000601 031F3F0001", "00020000000501 03021234"),
            ("00030000000601 01000000FF", "00030000002301 0120" + new string('0', 64)),
            ("00040000000601 0100FF0001", "00040000000401 010101")));
        await using var client = new ModbusTcpClient(new("127.0.0.1", peer.Port), 1, new InovanceModbusProfile(H3U));
        await client.ConnectAsync();
        var special = new PlcTagRequest("readonly", "D8000", PlcDataType.UInt16);
        var bits = new PlcTagRequest("data", "M0", PlcDataType.Bool, 256);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(special, (ushort)1)).Outcome);
        Assert.Equal(PlcErrorKind.Capacity, (await client.WriteAsync(bits, new bool[256])).Error?.Kind);
        var batch = await client.ReadManyAsync([special, special with { Address = "D7999" }, bits]);
        Assert.Equal(2u, batch.Results[0].Error?.NativeCode);
        Assert.Equal((ushort)0x1234, batch.Results[1].GetValueOrThrow());
        var values = (bool[])batch.Results[2].GetValueOrThrow();
        Assert.True(values[^1]);
        Assert.All(values[..255], b => Assert.False(b));
    }

    [Theory]
    [InlineData(Am600Cpu1608Tp)]
    [InlineData(Am610Cpu1608Tp)]
    public async Task Am_uses_Q_bytes_and_M_words(InovanceModel model)
    {
        await using var peer = new TcpPeer(Script(
            ("00010000000601 05000FFF00", "00010000000601 05000FFF00"),
            ("00020000000B01 10000F00020412345678", "00020000000601 10000F0002"),
            ("00030000000601 03000F0002", "00030000000701 030412345678")));
        var options = new PlcConnectionOptions("127.0.0.1", peer.Port);
        Assert.Throws<ArgumentException>(() => new InovanceModbusProfile(model));
        var profile = new InovanceModbusProfile(model, WordOrder.HighFirst);
        Assert.Throws<ArgumentException>(() => new ModbusSerialClient(SimulatedSerial(options), 1, profile, ModbusSerialMode.Ascii, 9600));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ModbusTcpClient(options, 255, profile));
        await using var client = new ModbusTcpClient(options, 1, profile);
        await client.ConnectAsync();
        Assert.True((await client.WriteAsync(new("out", "%QX1.7", PlcDataType.Bool), true)).IsSuccess);
        var t = new PlcTagRequest("data", "%MW15", PlcDataType.Int32);
        Assert.True((await client.WriteAsync(t, 0x12345678)).IsSuccess);
        Assert.Equal(0x12345678, (await client.ReadAsync<int>(t)).GetValueOrThrow());
    }

    [Fact]
    public async Task H5U_separates_B_and_R_at_same_offset_and_writes_last_Y()
    {
        await using var peer = new TcpPeer(Script(
            ("00010000000601 0130000001", "00010000000401 010101"),
            ("00020000000601 0330000001", "00020000000501 03025678"),
            ("00030000000601 05FFFFFF00", "00030000000601 05FFFFFF00")));
        await using var client = new ModbusTcpClient(new("127.0.0.1", peer.Port), 1, new InovanceModbusProfile(H5U));
        await client.ConnectAsync();
        var values = await client.ReadManyAsync([new("b", "B0", PlcDataType.Bool), new("r", "R0", PlcDataType.UInt16)]);
        Assert.True((bool)values.Results[0].GetValueOrThrow());
        Assert.Equal((ushort)0x5678, values.Results[1].GetValueOrThrow());
        Assert.True((await client.WriteAsync(new("y", "Y1777", PlcDataType.Bool), true)).IsSuccess);
    }

    [Fact]
    public async Task Am_rtu_coil_at_byte_one_bit_seven()
    {
        await using var peer = new TcpPeer(Script(("0105000FFF00BC39", "0105000FFF00BC39")));
        await using var client = new ModbusSerialClient(SimulatedSerial(new("127.0.0.1", peer.Port)), 1,
            new InovanceModbusProfile(Am600Cpu1608Tp, WordOrder.LowFirst), ModbusSerialMode.Rtu, 19200);
        await client.ConnectAsync();
        Assert.True((await client.WriteAsync(new("out", "%QX1.7", PlcDataType.Bool), true)).IsSuccess);
    }
}
