using System.Net;
using System.Net.Sockets;
using DBI.Drivers.Modbus.Server;
using DBI.Drivers.Modbus.TCP;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public sealed class ModbusServerTests
{
    static async Task<TcpClient> Connect(ModbusTcpServer server)
    {
        var socket = new TcpClient { NoDelay = true };
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await socket.ConnectAsync(server.LocalEndpoint!, cancel.Token);
        return socket;
    }

    static async Task Closed(NetworkStream stream)
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try { Assert.Equal(0, await stream.ReadAsync(new byte[1], cancel.Token)); }
        catch (IOException ex) when (ex.InnerException is SocketException) { }
    }

    [Fact]
    public async Task Start_fragmented_and_coalesced_frames_wrong_unit_exception_then_stop_restart()
    {
        var store = new ModbusStore();
        await using var server = new ModbusTcpServer(store, new() { UnitId = 17 });
        Assert.Null(server.LocalEndpoint);
        await Task.WhenAll(server.StartAsync(), server.StartAsync());
        Assert.Equal(IPAddress.Loopback, server.LocalEndpoint!.Address);
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var connection = await Connect(server);
        var stream = connection.GetStream();
        var first = Hex("1234 0000 0006 11 0600010019");
        foreach (var b in first) await stream.WriteAsync(new[] { b }, guard.Token);
        await ExpectAsync(stream, "1234 0000 0006 11 0600010019", guard.Token);
        await stream.WriteAsync(Hex("0001 0000 0006 12 060001FFFF " +
            "0002 0000 0006 11 03FFFF0001 0003 0000 0006 11 0300010001"), guard.Token);
        await ExpectAsync(stream, "0002 0000 0003 11 8302 0003 0000 0005 11 03020019", guard.Token);
        await stream.WriteAsync(Hex("0004 0000"), guard.Token);
        await Task.WhenAll(server.StopAsync(), server.StopAsync()).WaitAsync(guard.Token);
        Assert.Null(server.LocalEndpoint);
        Assert.Equal(0, server.ClientCount);
        await Closed(stream);
        await server.StartAsync();
        using var master = new ModbusTCPMaster("127.0.0.1", server.LocalEndpoint!.Port);
        master.Connect();
        Assert.Equal(25, master.ReadHoldingRegisters(17, 1, 1)[0]);
        master.Disconnect();
        await server.DisposeAsync();
        await server.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => server.StartAsync());
    }

    [Theory]
    [InlineData("0001 0001 0006 01")]
    [InlineData("0001 0000 0001 01")]
    [InlineData("0001 0000 00FF 01")]
    [InlineData("0001 0000 FFFF 01")]
    [InlineData("0001 0000 0006 01 06")]
    public async Task Invalid_mbap_or_incomplete_frame_drops_only_that_connection(string frame)
    {
        var store = new ModbusStore();
        await using var server = new ModbusTcpServer(store, new() { FrameTimeout = TimeSpan.FromMilliseconds(250) });
        await server.StartAsync();
        using var a = await Connect(server);
        using var b = await Connect(server);
        var first = a.GetStream();
        await first.WriteAsync(Hex(frame));
        await Closed(first);
        await b.GetStream().WriteAsync(Hex("ABCD00000006010300000001"));
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await ExpectAsync(b.GetStream(), "ABCD000000050103020000", guard.Token);
    }

    [Fact]
    public async Task Active_connection_limit_is_enforced_and_recovered_after_disconnect()
    {
        await using var server = new ModbusTcpServer(new ModbusStore(), new() { MaxClients = 1 });
        await server.StartAsync();
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        using var first = await Connect(server);
        await first.GetStream().WriteAsync(Hex("000100000006010300000001"), guard.Token);
        await ExpectAsync(first.GetStream(), "0001000000050103020000", guard.Token);
        using var second = await Connect(server);
        await Closed(second.GetStream());
        Assert.Equal(1, server.ClientCount);
        first.Close();
        while (server.ClientCount > 0) await Task.Delay(5, guard.Token);
        using var third = await Connect(server);
        await third.GetStream().WriteAsync(Hex("000200000006010300000001"), guard.Token);
        await ExpectAsync(third.GetStream(), "0002000000050103020000", guard.Token);
    }

    [Fact]
    public async Task Multiple_clients_never_observe_partial_multi_register_writes()
    {
        var store = new ModbusStore(0, 0, 16, 0);
        await using var server = new ModbusTcpServer(store);
        await server.StartAsync();
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var ct = guard.Token;
        using var writer = await Connect(server);
        using var reader = await Connect(server);
        async Task Write()
        {
            for (int i = 1; i <= 100; i++)
            {
                await writer.GetStream().WriteAsync(Hex($"00010000000B0110000000020400{i:X2}00{i:X2}"), ct);
                await ExpectAsync(writer.GetStream(), "000100000006011000000002", ct);
            }
        }
        async Task Read()
        {
            var response = new byte[13];
            for (int i = 0; i < 100; i++)
            {
                await reader.GetStream().WriteAsync(Hex("000200000006010300000002"), ct);
                await reader.GetStream().ReadExactlyAsync(response, ct);
                Assert.Equal(Hex("000200000007010304"), response[..9]);
                Assert.Equal(response[9..11], response[11..]);
                var words = store.Snapshot().HoldingRegisters;
                Assert.Equal(words[0], words[1]);
            }
        }
        await Task.WhenAll(Write(), Read());
        Assert.Equal(100, store.Snapshot().HoldingRegisters[0]);
        Assert.Equal(2, server.ClientCount);
        Assert.Equal(0, server.ClientFaults);
    }
}
