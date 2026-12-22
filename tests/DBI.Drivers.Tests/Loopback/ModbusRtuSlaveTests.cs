using System.Net;
using System.Net.Sockets;
using DBI.Drivers.Modbus.Server;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public class ModbusRtuSlaveTests
{
    static readonly ModbusRtuOptions Fast = new(1, 115200);
    static readonly TimeSpan Gap = Fast.InterFrame;

    [Theory]
    [InlineData(9600, 17188, 40105)]
    [InlineData(19200, 8594, 20053)]
    [InlineData(38400, 7500, 17500)]
    [InlineData(115200, 7500, 17500)]
    public void Timing_uses_eleven_bits_and_high_baud_fixed_intervals(int baud, long interChar, long interFrame)
    {
        var timing = new ModbusRtuOptions(1, baud);
        Assert.Equal(interChar, timing.InterCharacter.Ticks);
        Assert.Equal(interFrame, timing.InterFrame.Ticks);
    }

    [Fact]
    public void Serial_spec_crc_example_0207_and_application_exception()
    {
        var receiver = new ModbusRtuSlave(new ModbusStore(), new(2, 115200)).CreateReceiver();
        Assert.Null(receiver.Receive(Hex("02074112"), Gap));
        Assert.Equal(Hex("0287017230"), receiver.Flush(Gap));
        Assert.Null(receiver.Flush(Gap));
        Assert.False(receiver.HasPendingFrame);
    }

    [Fact]
    public void Exact_gap_boundaries_and_broadcast_write_without_ack()
    {
        var store = new ModbusStore();
        var receiver = new ModbusRtuSlave(store, Fast).CreateReceiver();
        Assert.Null(receiver.Receive(Hex("01060000"), Gap));
        Assert.Null(receiver.Receive(Hex("123484BD"), Fast.InterCharacter));
        Assert.Null(receiver.Flush(Gap - TimeSpan.FromTicks(1)));
        Assert.Equal(0, store.Snapshot().HoldingRegisters[0]);
        Assert.Equal(Hex("01060000123484BD"), receiver.Receive(Hex("00060001ABCD677E"), Gap));
        Assert.Null(receiver.Flush(Gap));
        Assert.Equal(1, receiver.BroadcastWrites);
        Assert.Equal(new ushort[] { 0x1234, 0xabcd }, store.Snapshot().HoldingRegisters[..2]);
        Assert.Null(receiver.Receive(Hex("000300000002C5DA"), Gap));
        Assert.Null(receiver.Flush(Gap));
        Assert.Equal(1, receiver.BroadcastWrites);
        Assert.Null(receiver.Receive(Hex("010300000002C40B"), Gap));
        Assert.Equal(Hex("0103041234ABCD0020"), receiver.Flush(Gap));
        Assert.Null(receiver.Receive(Hex("0103FFFF0002C42F"), Gap));
        Assert.Equal(Hex("018302C0F1"), receiver.Flush(Gap));
        Assert.Equal(0, receiver.InvalidFrames);
    }

    [Fact]
    public void Bad_crc_mid_frame_gap_wrong_unit_too_long_or_truncated_frames_are_silent()
    {
        var store = new ModbusStore();
        var receiver = new ModbusRtuSlave(store, Fast).CreateReceiver();
        receiver.Receive(Hex("01060000123484BD"), Gap - TimeSpan.FromTicks(1));
        Assert.Null(receiver.Flush(Gap));
        receiver.Receive(Hex("01060000"), Gap);
        receiver.Receive(Hex("123484BD"), Fast.InterCharacter + TimeSpan.FromTicks(1));
        Assert.Null(receiver.Flush(Gap));
        foreach (var frame in new[] { Hex("01060000123484BE"), Hex("0106"), Hex("020600001234848E"),
            Hex("01060000123484BD01060000123484BD"), new byte[257], Hex("00060001ABCD677F") })
        {
            receiver.Receive(frame, Gap);
            Assert.Null(receiver.Flush(Gap));
        }
        Assert.Equal(7, receiver.InvalidFrames);
        Assert.Equal(0, receiver.BroadcastWrites);
        Assert.All(store.Snapshot().HoldingRegisters, word => Assert.Equal(0, word));
        Assert.Null(receiver.Receive(Hex("01050000FF008C3A"), Gap));
        Assert.Equal(Hex("01050000FF008C3A"), receiver.Flush(Gap));
        Assert.Equal(1, store.Snapshot().Coils[0]);
    }

    [Fact]
    public async Task Stream_loop_honors_silence_replies_stops_and_restarts()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = guard.Token;
        var store = new ModbusStore();
        var slave = new ModbusRtuSlave(store, new(1, 2400));
        for (int i = 0; i < 2; i++)
        {
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(ct);
            using var client = new TcpClient { NoDelay = true };
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, ct);
            using var connection = await listener.AcceptTcpClientAsync(ct);
            var worker = slave.RunAsync(connection.GetStream(), cancel.Token);
            Assert.True(slave.IsRunning);
            await Assert.ThrowsAsync<InvalidOperationException>(() => slave.RunAsync(connection.GetStream(), ct));
            var peer = client.GetStream();
            await Task.Delay(40, ct); // initial t3.5
            await peer.WriteAsync(Hex("01060000123484BD"), ct);
            await ExpectAsync(peer, "01060000123484BD", ct);
            await Task.Delay(40, ct);
            await peer.WriteAsync(Hex("010300000001840A"), ct);
            await ExpectAsync(peer, "0103021234B533", ct);
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => worker.WaitAsync(ct));
            Assert.False(slave.IsRunning);
        }
    }

    [Theory]
    [InlineData(0, 9600)]
    [InlineData(248, 9600)]
    [InlineData(1, 0)]
    public void Invalid_address_and_baud_fail_locally(byte address, int baud)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new ModbusRtuSlave(new ModbusStore(), new(address, baud)));
}
