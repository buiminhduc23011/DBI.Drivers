using DBI.Drivers.Core;
using DBI.Drivers.Modbus.Profiles;
using static DBI.Drivers.Modbus.Profiles.SchneiderCpu;
using static DBI.Drivers.Tests.Contract.ModbusAsciiContract;
using static DBI.Drivers.Tests.Contract.OmronHostLinkContract;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public sealed class SchneiderTests
{
    [Fact]
    public async Task M221_iec_and_one_based_references_have_same_pdu()
    {
        await using var peer = new TcpPeer(Script(
            ("00010000000BFF 10000000020456781234", "000100000006FF 1000000002"),
            ("000200000006FF 050000FF00", "000200000006FF 050000FF00"),
            ("000300000006FF 0300000002", "000300000007FF 030456781234"),
            ("000400000006FF 0100000001", "000400000004FF 010101")));
        await using var client = new ModbusTcpClient(new("127.0.0.1", peer.Port), 255, new SchneiderModbusProfile(Tm221Ce24R));
        await client.ConnectAsync();
        var d = new PlcTagRequest("number", "%MW0", PlcDataType.Int32);
        var b = new PlcTagRequest("contact", "%M0", PlcDataType.Bool);
        Assert.True((await client.WriteAsync(d, 0x12345678)).IsSuccess);
        Assert.True((await client.WriteAsync(b, true)).IsSuccess);
        var values = await client.ReadManyAsync([d, new("lo", "40001", PlcDataType.UInt16),
            new("hi", "400002", PlcDataType.UInt16), b with { Address = "000001" }, b]);
        Assert.Equal(new object[] { 0x12345678, (ushort)0x5678, (ushort)0x1234, true, true },
            values.Results.Select(x => x.GetValueOrThrow()));
    }

    [Theory]
    [InlineData(Tm241Ce24R)]
    [InlineData(Tm251Mese)]
    [InlineData(Tm262L01Mese8T)]
    public async Task Embedded_server_restricts_bits_and_separates_diagnostic_window(SchneiderCpu cpu)
    {
        await using var peer = new TcpPeer(Script(
            ("000100000006FF 06EA5F1995", "000100000006FF 06EA5F1995"),
            ("000200000006FF 03EA5F0001", "000200000005FF 03021995"),
            ("000300000006FF 03EA600001", "000300000003FF 8302"),
            ("000400000006FF 0300020003", "000400000009FF 0306123456789ABC")));
        await using var client = new ModbusTcpClient(new("127.0.0.1", peer.Port), 255,
            new SchneiderModbusProfile(cpu, WordOrder.HighFirst));
        await client.ConnectAsync();
        var last = new PlcTagRequest("last", "%MW59999", PlcDataType.UInt16);
        var sys = last with { Address = "460001" };
        Assert.True((await client.WriteAsync(last, (ushort)6549)).IsSuccess);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(sys, (ushort)1)).Outcome);
        var batch = await client.ReadManyAsync([last, sys, last with { Count = 2 },
            new("bad", "%M0", PlcDataType.Bool), new("bad2", "00001", PlcDataType.Bool)]);
        Assert.Equal((ushort)6549, batch.Results[0].GetValueOrThrow());
        Assert.Equal(2u, batch.Results[1].Error?.NativeCode);
        Assert.All(batch.Results.Skip(2), r => Assert.Equal(PlcErrorKind.Address, r.Error?.Kind));
        Assert.Equal(new ushort[] { 0x1234, 0x5678, 0x9abc },
            (await client.ReadAsync<ushort[]>(last with { Address = "%MW2", Count = 3 })).GetValueOrThrow());
    }

    [Theory]
    [InlineData(Tm221Ce24R, ModbusSerialMode.Rtu)]
    [InlineData(Tm221Ce24R, ModbusSerialMode.Ascii)]
    [InlineData(Tm241Ce24R, ModbusSerialMode.Rtu)]
    [InlineData(Tm251Mese, ModbusSerialMode.Ascii)]
    [InlineData(Tm262L01Mese8T, ModbusSerialMode.Rtu)]
    public async Task Serial_zero_based_offset_and_inclusive_end(SchneiderCpu cpu, ModbusSerialMode mode)
    {
        string Frame(string rtu, string ascii) => mode == ModbusSerialMode.Rtu ? rtu : Line(ascii);
        string write = Frame("01060000123484BD", ":010600001234B3");
        await using var peer = new TcpPeer(Script((write, write),
            (Frame("010300020003A40B", ":010300020003F7"), Frame("010306123456789ABC6943", ":010306123456789ABC8C"))));
        await using var client = new ModbusSerialClient(SimulatedSerial(new("127.0.0.1", peer.Port)), 1,
            new SchneiderModbusProfile(cpu, WordOrder.LowFirst), mode, 19200);
        await client.ConnectAsync();
        Assert.True((await client.WriteAsync(new("word", "400001", PlcDataType.UInt16), (ushort)0x1234)).IsSuccess);
        var values = await client.ReadAsync<ushort[]>(new("data", "40003", PlcDataType.UInt16, 3));
        Assert.Equal(new ushort[] { 0x1234, 0x5678, 0x9abc }, values.GetValueOrThrow());
    }

    [Theory]
    [InlineData("40000")]
    [InlineData("400000")]
    [InlineData("4001")]
    [InlineData("4000001")]
    [InlineData("48001")]
    [InlineData("30001")]
    [InlineData("%MW-1")]
    [InlineData("%MW0:X2")]
    [InlineData("%MD1")]
    [InlineData("HR0")]
    [InlineData("%MW8000")]
    [InlineData("%MW60012")]
    public void Invalid_reference_is_local(string name)
    {
        var profile = new SchneiderModbusProfile(Tm221Ce24R);
        Assert.Throws<PlcException>(() => profile.Resolve(new("w", name, PlcDataType.UInt16), 1, false));
    }

    [Fact]
    public void M221_legacy_bit_range_and_tcp_unit_do_not_leak()
    {
        var old = new SchneiderModbusProfile(Tm221Ce24R, m221BeforeV13: true);
        var current = new SchneiderModbusProfile(Tm221Ce24R);
        var bit = new PlcTagRequest("bit", "%M511", PlcDataType.Bool);
        Assert.Equal(511, old.Resolve(bit, 1, true).Address);
        Assert.Throws<PlcException>(() => old.Resolve(bit, 2, true));
        Assert.Equal(1023, current.Resolve(bit with { Address = "01024" }, 1, true).Address);
        Assert.Throws<PlcException>(() => current.Resolve(bit with { Address = "00000" }, 1, true));
        Assert.Throws<PlcException>(() => current.Resolve(bit with { Address = "%MW0" }, 1, true));
        Assert.Throws<ArgumentException>(() => new SchneiderModbusProfile(Tm241Ce24R));
        Assert.Throws<ArgumentException>(() => new ModbusTcpClient(new("127.0.0.1", 1), 1, current));
    }
}
