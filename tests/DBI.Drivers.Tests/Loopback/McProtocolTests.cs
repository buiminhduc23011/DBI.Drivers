using DBI.Drivers.Core;
using DBI.Drivers.McProtocol;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public class McProtocolTests
{
    const string Header = "5000 00 FF FF03 00 ";
    const string Response = "D000 00 FF FF03 00 ";
    const string ReadD = Header + "0C00 0000 0104 0000 640000 A8 0100";
    const string ReadM = Header + "0C00 0000 0104 0100 640000 90 0100";
    const string Word = Response + "0400 0000 9519";
    const string Ack = Response + "0200 0000";
    static McProtocolClient Client(TcpPeer peer) => new(new(new("127.0.0.1", peer.Port)));

    [Fact]
    public async Task Fx5_cpu_manual_examples_for_0401_and_1401()
    {
        // JY997D56001K pp. 70, 71, 75. Fixtures are literal, including header lengths.
        await using var peer = new TcpPeer(Script(
            (Header + "0C00 0000 0104 0100 640000 90 0800", Response + "0600 0000 00010011"),
            (Header + "0C00 0000 0104 0000 640000 90 0200", Response + "0600 0000 34120200"),
            (Header + "1000 0000 0114 0100 640000 90 0800 11001100", Ack),
            (Header + "1200 0000 0114 0000 640000 A8 0300 951902123011", Ack),
            (Header + "0E00 0000 0114 0100 640000 90 0300 1010", Ack),
            (Header + "0C00 0000 0104 0100 640000 90 0300", Response + "0400 0000 0110")));
        await using var mc = Client(peer);
        await mc.ConnectAsync();
        Assert.Equal(new ushort[] { 0, 0, 0, 1, 0, 0, 1, 1 }, await mc.ReadAsync(new(0x90, 100), true, 8));
        Assert.Equal(new ushort[] { 0x1234, 2 }, await mc.ReadAsync(new(0x90, 100), false, 2));
        await mc.WriteAsync(new(0x90, 100), true, [1, 1, 0, 0, 1, 1, 0, 0]);
        await mc.WriteAsync(new(0xA8, 100), false, [6549, 4610, 4400]);
        await mc.WriteAsync(new(0x90, 100), true, [1, 0, 1]);
        Assert.Equal(new ushort[] { 0, 1, 1 }, await mc.ReadAsync(new(0x90, 100), true, 3));
    }

    [Fact]
    public async Task Random_read_0403_matches_Fx5_example_page_80()
    {
        await using var peer = new TcpPeer(Script((
            Header + "2400 0000 0304 0000 0403 000000A8 000000C2 64000090 2000009C DC0500A8 6001009D 57040090",
            Response + "1600 0000 9519 0212 3020 4948 4E4F544C AFB9DEC3 B7BC DDBA")));
        await using var mc = Client(peer);
        await mc.ConnectAsync();
        var data = await mc.ReadRandomAsync([new(0xa8, 0), new(0xc2, 0), new(0x90, 100), new(0x9c, 0x20)],
            [new(0xa8, 1500), new(0x9d, 0x160), new(0x90, 1111)]);
        Assert.Equal(new ushort[] { 6549, 4610, 0x2030, 0x4849 }, data.Words);
        Assert.Equal(new uint[] { 0x4c544f4e, 0xc3deb9af, 0xbaddbcb7 }, data.DoubleWords);
    }

    [Fact]
    public async Task Configured_route_and_timer_are_on_wire()
    {
        await using var peer = new TcpPeer(Script((
            "5000 01 02 2301 03 0C00 0A00 0104 0000 563412 A8 0100",
            "D000 01 02 2301 03 0400 0000 3412")));
        await using var mc = new McProtocolClient(new(new("127.0.0.1", peer.Port))
            { Route = new(1, 2, 0x123, 3), MonitoringTimer = 10 });
        await mc.ConnectAsync();
        Assert.Equal((ushort)0x1234, (await mc.ReadAsync(new(0xa8, 0x123456), false, 1))[0]);
    }

    [Theory]
    [InlineData("D40000FFFF0300040000009519")]
    [InlineData("D00001FFFF0300040000009519")]
    [InlineData("D00000FFFE0300040000009519")]
    [InlineData("D00000FFFF0301 0400 0000 9519")]
    [InlineData(Response + "FFFF0000")]
    [InlineData(Response + "00000000")]
    [InlineData(Response + "0300 51C0 00")]
    [InlineData(Response + "0B00 51C0 00FFFF0300 0114 0000")]
    [InlineData(Response + "0B00 51C0 00FFFF0300 0104 0100")]
    [InlineData(Response + "0B00 51C0 00FFFF0301 0104 0000")]
    public async Task Malformed_route_length_command_or_error_discards_session(string response)
    {
        await using var peer = new TcpPeer(Script((ReadD, response)));
        await using var mc = Client(peer);
        await mc.ConnectAsync();
        var error = await Assert.ThrowsAsync<PlcException>(() => mc.ReadAsync(new(0xa8, 100), false, 1));
        Assert.Equal(PlcErrorKind.Frame, error.Error.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, mc.State);
    }

    [Theory]
    [InlineData("01")]
    [InlineData("20")]
    [InlineData("FF")]
    public async Task Odd_bit_payload_checks_value_and_padding(string data)
    {
        await using var peer = new TcpPeer(Script((ReadM, Response + "0300 0000 " + data)));
        await using var mc = Client(peer);
        await mc.ConnectAsync();
        var error = await Assert.ThrowsAsync<PlcException>(() => mc.ReadAsync(new(0x90, 100), true, 1));
        Assert.Equal(PlcErrorKind.Frame, error.Error.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, mc.State);
    }

    [Theory]
    [InlineData(Response + "0B00 51C0 00FFFF0300 0104 0000")]
    [InlineData(Response + "0200 51C0")]
    public async Task Valid_end_code_keeps_session(string response)
    {
        await using var peer = new TcpPeer(Script((ReadD, response), (ReadD, Word)));
        await using var mc = Client(peer);
        await mc.ConnectAsync();
        var error = await Assert.ThrowsAsync<PlcException>(() => mc.ReadAsync(new(0xa8, 100), false, 1));
        Assert.Equal(PlcErrorKind.Device, error.Error.Kind);
        Assert.Equal(0xc051u, error.Error.NativeCode);
        Assert.Equal(PlcConnectionState.Communicating, mc.State);
        Assert.Equal((ushort)6549, (await mc.ReadAsync(new(0xa8, 100), false, 1))[0]);
    }

    [Fact]
    public async Task Bounds_before_wire()
    {
        await using var mc = new McProtocolClient(new(new("127.0.0.1", 1)));
        await Assert.ThrowsAsync<PlcException>(() => mc.ReadAsync(new(0x90, 0), true, 3585));
        await Assert.ThrowsAsync<PlcException>(() => mc.ReadAsync(new(0xa8, 0), false, 961));
        await Assert.ThrowsAsync<PlcException>(() => mc.ReadAsync(new(0xa8, 0xffffff), false, 2));
        await Assert.ThrowsAsync<PlcException>(() => mc.WriteAsync(new(0x90, 0), true, [2]));
        await Assert.ThrowsAsync<PlcException>(() => mc.ReadRandomAsync([], []));
        await Assert.ThrowsAsync<PlcException>(() => mc.ReadRandomAsync(new McDevice[193], []));
        Assert.Throws<ArgumentException>(() => new McProtocolClient(new(new("127.0.0.1", 1)) { Route = new(0, 1) }));
    }
}
