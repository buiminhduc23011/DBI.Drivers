using DBI.Drivers.Core;
using DBI.Drivers.Tests.Loopback;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Contract;

/// <summary>Common scenarios for register clients using a single request/response TCP session.</summary>
public abstract class PlcClientContract
{
    protected abstract IPlcClient Create(PlcConnectionOptions options, PlcSessionServices? services = null);
    protected abstract PlcTagRequest Tag { get; }
    protected abstract string Read { get; }
    protected abstract string Success { get; }
    protected abstract string Write { get; }
    protected abstract string Ack { get; }
    protected abstract string Error { get; }
    protected abstract uint NativeCode { get; }
    protected virtual ushort Sample => 6549;
    protected virtual string At(string frame, int sequence) => frame;
    static PlcConnectionOptions Settings(TcpPeer peer) => new("127.0.0.1", peer.Port);

    [Fact]
    public async Task No_implicit_io_bad_input_and_disposal_are_local()
    {
        await using var peer = new TcpPeer();
        await using var client = Create(Settings(peer));
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        var read = await client.ReadAsync<ushort>(Tag);
        Assert.False(read.IsGood);
        Assert.Equal(PlcErrorKind.Disconnected, read.Error?.Kind);
        Assert.Throws<PlcException>(() => read.GetValueOrThrow());
        Assert.Equal(PlcErrorKind.Address, (await client.ReadAsync<ushort>(Tag with { Address = "?" })).Error?.Kind);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(Tag, -1)).Outcome);
        Assert.Equal(PlcErrorKind.Conversion, (await client.ReadAsync<float>(Tag)).Error?.Kind);
        await client.DisposeAsync();
        await client.DisposeAsync();
        Assert.Equal(PlcConnectionState.Disposed, client.State);
        Assert.Equal(PlcErrorKind.Disposed, (await client.ReadAsync<ushort>(Tag)).Error?.Kind);
        Assert.False(peer.Pending);
    }

    [Fact]
    public async Task Fragmented_read_write_device_error_and_diagnostics()
    {
        await using var peer = new TcpPeer(async (s, ct) =>
        {
            await ExpectAsync(s, Read, ct);
            foreach (var b in Hex(Success)) await s.WriteAsync(new byte[] { b }, ct);
            await Script((At(Write, 2), At(Ack, 2)), (At(Read, 3), At(Error, 3)), (At(Read, 4), At(Success, 4)))(s, ct);
        });
        await using var client = Create(Settings(peer), new() { TrafficCapacity = 128 });
        await client.ConnectAsync();
        Assert.Equal(PlcConnectionState.Open, client.State);
        var result = await client.ReadAsync<ushort>(Tag);
        Assert.Equal(Tag.Id, result.Id);
        Assert.Equal(Sample, result.GetValueOrThrow());
        Assert.Equal(PlcConnectionState.Communicating, client.State);
        Assert.Equal(TimeSpan.Zero, result.TimestampUtc.Offset);
        Assert.Equal(TimestampSource.Client, result.TimestampSource);
        var write = await client.WriteAsync(Tag, Sample);
        Assert.True(write.IsSuccess);
        var error = await client.ReadAsync<ushort>(Tag);
        Assert.Equal(PlcQuality.Bad, error.Quality);
        Assert.Equal(PlcErrorKind.Device, error.Error?.Kind);
        Assert.Equal(NativeCode, error.Error?.NativeCode);
        Assert.True((await client.ReadAsync<ushort>(Tag)).IsGood);
        await client.DisconnectAsync();
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        var events = new List<PlcTraffic>();
        var reader = Assert.IsAssignableFrom<IPlcTrafficSource>(client).Traffic!;
        while (reader.TryRead(out var e)) events.Add(e);
        Assert.Equal(4, events.Count(e => e.Direction == TrafficDirection.Completed));
        Assert.Equal(Hex(Success).Length, events.Where(e => e.RequestId == 1 && e.Direction == TrafficDirection.Receive).Sum(e => e.ByteCount));
        Assert.Contains(events, e => e.Error?.NativeCode == NativeCode);
    }

    [Fact]
    public async Task Partial_response_disconnects_then_reconnects_on_explicit_request()
    {
        await using var peer = new TcpPeer(Script((Read, Success[..4])), Script((At(Read, 2), At(Success, 2))));
        await using var client = Create(Settings(peer));
        await client.ConnectAsync();
        Assert.Equal(PlcErrorKind.Transport, (await client.ReadAsync<ushort>(Tag)).Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        await client.ConnectAsync();
        Assert.Equal(Sample, (await client.ReadAsync<ushort>(Tag)).GetValueOrThrow());
    }

    [Fact]
    public async Task Read_retry_is_bounded_and_uses_a_new_connection()
    {
        await using var peer = new TcpPeer(Script((Read, "")), Script((At(Read, 2), At(Success, 2))));
        await using var client = Create(Settings(peer) with { ReadRetries = 1, RetryDelay = TimeSpan.FromMilliseconds(5) });
        await client.ConnectAsync();
        Assert.Equal(Sample, (await client.ReadAsync<ushort>(Tag)).GetValueOrThrow());
        Assert.False(peer.Pending);
    }

    [Fact]
    public async Task Lost_write_reply_is_uncertain_and_never_retried()
    {
        await using var peer = new TcpPeer(async (s, ct) =>
        {
            await ExpectAsync(s, Write, ct);
            Assert.Equal(0, await s.ReadAsync(new byte[1], ct));
        });
        await using var client = Create(Settings(peer) with { ReadRetries = 2, TransactionTimeout = TimeSpan.FromMilliseconds(250) });
        await client.ConnectAsync();
        var result = await client.WriteAsync(Tag, Sample);
        Assert.Equal(PlcWriteOutcome.Unknown, result.Outcome);
        Assert.Equal(PlcQuality.Uncertain, result.Quality);
        Assert.Equal(PlcErrorKind.Timeout, result.Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        Assert.False(peer.Pending);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancel_after_send_closes_session_and_preserves_write_uncertainty(bool write)
    {
        using var sent = new CancellationTokenSource();
        await using var peer = new TcpPeer(async (s, ct) =>
        {
            await ExpectAsync(s, write ? Write : Read, ct);
            await s.WriteAsync(Hex(write ? Ack : Success).AsMemory(0, 1), ct);
            // Stay connected until the client aborts. A simultaneous peer FIN would race cancellation.
            Assert.Equal(0, await s.ReadAsync(new byte[1], ct));
        });
        await using var client = Create(Settings(peer), new() { TrafficCapacity = 16 });
        await client.ConnectAsync();
        var reader = ((IPlcTrafficSource)client).Traffic!;
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        async Task CancelOnFirstByteAsync()
        {
            while ((await reader.ReadAsync(guard.Token)).Direction != TrafficDirection.Receive) { }
            await sent.CancelAsync();
        }
        var cancel = CancelOnFirstByteAsync();
        if (write)
        {
            var result = await client.WriteAsync(Tag, Sample, sent.Token);
            Assert.Equal(PlcWriteOutcome.Unknown, result.Outcome);
            Assert.Equal(PlcErrorKind.Cancelled, result.Error?.Kind);
        }
        else Assert.Equal(PlcErrorKind.Cancelled, (await client.ReadAsync<ushort>(Tag, sent.Token)).Error?.Kind);
        await cancel;
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    [Fact]
    public async Task Serialization_queue_limit_and_cancel_before_send()
    {
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var peer = new TcpPeer(async (s, ct) =>
        {
            await ExpectAsync(s, Read, ct);
            received.SetResult();
            await resume.Task.WaitAsync(ct);
            Assert.False(s.DataAvailable);
            await s.WriteAsync(Hex(Success), ct);
            await Script((At(Write, 2), At(Ack, 2)))(s, ct);
        });
        await using var client = Create(Settings(peer) with { MaxPending = 2 });
        await client.ConnectAsync();
        var first = client.ReadAsync<ushort>(Tag);
        await received.Task.WaitAsync(TimeSpan.FromSeconds(3));
        using var stop = new CancellationTokenSource();
        var cancelled = client.WriteAsync(Tag, Sample, stop.Token);
        var full = await client.ReadAsync<ushort>(Tag);
        Assert.Equal(PlcErrorKind.Capacity, full.Error?.Kind);
        await stop.CancelAsync();
        Assert.Equal(PlcWriteOutcome.NotSent, (await cancelled).Outcome);
        var second = client.WriteAsync(Tag, Sample);
        resume.SetResult();
        Assert.True((await first).IsGood);
        Assert.True((await second).IsSuccess);
    }

    [Fact]
    public async Task Dispose_aborts_in_flight_request_and_queued_write()
    {
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var peer = new TcpPeer(async (s, ct) =>
        {
            await ExpectAsync(s, Read, ct);
            received.SetResult();
            Assert.Equal(0, await s.ReadAsync(new byte[1], ct));
        });
        await using var client = Create(Settings(peer));
        await client.ConnectAsync();
        var reading = client.ReadAsync<ushort>(Tag);
        await received.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var queued = client.WriteAsync(Tag, Sample);
        await Task.WhenAll(client.DisposeAsync().AsTask(), client.DisposeAsync().AsTask()).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False((await reading).IsGood);
        Assert.Equal(PlcWriteOutcome.NotSent, (await queued).Outcome);
        Assert.Equal(PlcConnectionState.Disposed, client.State);
    }
}
