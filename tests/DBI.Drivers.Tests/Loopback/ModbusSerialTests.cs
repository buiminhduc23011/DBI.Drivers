using DBI.Drivers.Core;
using DBI.Drivers.Modbus.Profiles;
using DBI.Drivers.Tests.Contract;
using static DBI.Drivers.Tests.Contract.ModbusAsciiContract;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public class ModbusSerialTests
{
    static ModbusSerialClient Create(int port, ModbusSerialMode mode, int baud = 19200, byte unit = 1)
        => new(OmronHostLinkContract.SimulatedSerial(new("127.0.0.1", port)), unit,
            new ModbusPduProfile(WordOrder.LowFirst), mode, baud);

    [Theory]
    [InlineData("010302199573BA", ":01030219954B")]
    [InlineData("020302199537BB", ":02030219954B")]
    [InlineData("01030100F048", ":01030100FB")]
    [InlineData("010402199572CF", ":01040219954B")]
    [InlineData("0183004130", ":0183007C")]
    [InlineData("0103FF", ":GG030219954B")]
    [InlineData("01030419950000ED43", "?01030219954C")]
    public async Task Serial_rejects_bad_checksum_unit_length_function_or_data(string rtu, string ascii)
    {
        await using var peer = new TcpPeer(Script(("01031000000180CA", rtu)), Script((Line(":010310000001EB"), Line(ascii))));
        foreach (var mode in new[] { ModbusSerialMode.Rtu, ModbusSerialMode.Ascii })
        {
            await using var client = Create(peer.Port, mode);
            await client.ConnectAsync();
            var result = await client.ReadAsync<ushort>(new("d", "HR4096", PlcDataType.UInt16));
            Assert.Equal(PlcErrorKind.Frame, result.Error?.Kind);
            Assert.Equal(PlcConnectionState.Disconnected, client.State);
        }
    }

    [Fact]
    public async Task Timing_and_unit_constraints_are_checked_before_open()
    {
        await using var peer = new TcpPeer();
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(peer.Port, ModbusSerialMode.Rtu, unit: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(peer.Port, ModbusSerialMode.Ascii, unit: 248));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(peer.Port, ModbusSerialMode.Rtu, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(peer.Port, (ModbusSerialMode)42));
        await using var slow = Create(peer.Port, ModbusSerialMode.Rtu, 9600);
        await using var fast = Create(peer.Port, ModbusSerialMode.Rtu, 38400);
        Assert.Equal(TimeSpan.FromMilliseconds(5), slow.InterFrame);
        Assert.Equal(TimeSpan.FromMilliseconds(2), fast.InterFrame);
        Assert.False(peer.Pending);
    }
}
