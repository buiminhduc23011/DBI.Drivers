using DBI.Drivers.Beckhoff;
using DBI.Drivers.Core;
using Samples.Beckhoff;

namespace DBI.Drivers.Tests.Loopback;

public sealed class BeckhoffTests
{
    static readonly PlcTagRequest Count = new("count", "MAIN.Count", PlcDataType.Int32);
    static readonly PlcTagRequest Enabled = new("enabled", "MAIN.Enabled", PlcDataType.Bool);
    static readonly PlcTagRequest Serial = new("sn", "MAIN.Serial", PlcDataType.UInt16);
    static readonly PlcTagRequest Name = new("name", "MAIN.Name", PlcDataType.String, 6);
    static readonly PlcTagRequest Data = new("data", "MAIN.Data", PlcDataType.Bytes, 3);

    static BeckhoffOptions Options(AdsPeer peer) => new("127.0.0.1.1.2", 851, peer.Port);

    [Theory]
    [InlineData("1.2.3.4.5", 851, 1000)]
    [InlineData("1.2.3.4.5.256", 851, 1000)]
    [InlineData("1.2.3.4.5.06", 851, 1000)]
    [InlineData("1.2.3.4.5.6", 0, 1000)]
    [InlineData("1.2.3.4.5.6", 851, 65536)]
    public void Reject_invalid_route(string netId, int port, int routerPort) =>
        Assert.ThrowsAny<ArgumentException>(() => new BeckhoffClient(new(netId, port, routerPort)));

    [Fact]
    public async Task Validate_tags_before_io_and_check_symbol_metadata_before_handle()
    {
        await using var peer = new AdsPeer();
        await using var client = new BeckhoffClient(Options(peer));
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        Assert.Equal(PlcErrorKind.Disconnected, (await client.ReadAsync<int>(Count)).Error!.Kind);
        await client.ConnectAsync();
        foreach (var address in new[] { " ", ".A", "MAIN.[1]", "MAIN.X[1:3]", "MAIN..Count", "MAIN.Count\0", "MAIN.Count\r" })
            Assert.Equal(PlcErrorKind.Address, (await client.ReadAsync<int>(Count with { Address = address })).Error!.Kind);
        Assert.False((await client.ReadAsync<uint>(Count)).IsGood);
        Assert.False((await client.ReadAsync<int>(Count with { WordOrder = WordOrder.HighFirst })).IsGood);
        Assert.False((await client.WriteAsync(Name, "123456")).IsSuccess);
        Assert.False((await client.WriteAsync(Name, "ß")).IsSuccess);
        Assert.False((await client.WriteAsync(Data, new byte[4])).IsSuccess);
        Assert.False((await client.WriteAsync(new("x", "MAIN.X[0]", PlcDataType.Float32), float.NaN)).IsSuccess);
        Assert.Equal(0, peer.Metadata);
        Assert.Equal(PlcErrorKind.Conversion, (await client.ReadAsync<float>(Count with { DataType = PlcDataType.Float32 })).Error!.Kind);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(Serial, (ushort)4)).Outcome);
        Assert.Equal(0, peer.Created);
        Assert.Equal(0, peer.Writes);
        Assert.Equal(0, peer.Reads);
    }

    [Fact]
    public async Task Concurrent_reads_share_handle_and_gracefully_release()
    {
        await using var peer = new AdsPeer();
        await using var client = new BeckhoffClient(Options(peer));
        await client.ConnectAsync();
        await client.ConnectAsync();
        var values = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => client.ReadAsync<int>(Count)));
        Assert.All(values, r => Assert.Equal(42, r.GetValueOrThrow()));
        Assert.Equal(12, peer.Reads);
        Assert.Equal(1, peer.Metadata);
        Assert.Equal(1, peer.Created);
        Assert.True((await client.WriteAsync(Count, -42)).IsSuccess);
        Assert.Equal(-42, (await client.ReadAsync<int>(Count)).GetValueOrThrow());
        await client.DisconnectAsync();
        Assert.Equal(1, peer.Released);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        await client.DisposeAsync();
        await client.DisposeAsync();
        Assert.Equal(PlcErrorKind.Disposed, (await client.ReadAsync<int>(Count)).Error!.Kind);
    }

    [Fact]
    public async Task Typed_string_array_and_float()
    {
        await using var peer = new AdsPeer();
        await using var client = new BeckhoffClient(Options(peer));
        await client.ConnectAsync();
        Assert.Equal("ABC", (await client.ReadAsync<string>(Name)).GetValueOrThrow());
        Assert.Equal(1f, (await client.ReadAsync<float>(new("x", "MAIN.X[0]", PlcDataType.Float32))).GetValueOrThrow());
        var utf = Name with { Text = new(PlcEncoding.Utf8) };
        Assert.True((await client.WriteAsync(utf, "Việ")).IsSuccess);
        Assert.Equal("Việ", (await client.ReadAsync<string>(utf)).GetValueOrThrow());
        Assert.True((await client.WriteAsync(Data, new byte[] { 5, 4, 3 })).IsSuccess);
        Assert.Equal(new byte[] { 5, 4, 3 }, (await client.ReadAsync<byte[]>(Data)).GetValueOrThrow());
    }

    [Fact]
    public async Task Sum_read_deduplicates_preserves_order_sizes_and_individual_error_codes()
    {
        await using var peer = new AdsPeer { FailSumPath = "MAIN.Enabled" };
        await using var client = new BeckhoffClient(Options(peer) with { MaxSumCommands = 3 });
        await client.ConnectAsync();
        var batch = await client.ReadManyAsync([Count, Enabled, Serial, Count with { Id = "again" },
            Name, Data, Data, Count with { Address = "MAIN.Missing" }, Count with { Address = "!" }]);
        var r = batch.Results;
        Assert.Equal(9, r.Count);
        Assert.Equal(42, r[0].GetValueOrThrow());
        Assert.Equal(0x704u, r[1].Error?.NativeCode);
        Assert.Null(r[1].Value);
        Assert.Equal((ushort)0x1234, r[2].GetValueOrThrow());
        Assert.Equal("again", r[3].Id);
        Assert.Equal(42, r[3].Value);
        Assert.Equal("ABC", r[4].GetValueOrThrow());
        Assert.Equal(new byte[] { 1, 2, 3 }, (byte[])r[5].GetValueOrThrow());
        Assert.NotSame(r[5].Value, r[6].Value);
        Assert.Equal(0x710u, r[7].Error?.NativeCode);
        Assert.Equal(PlcErrorKind.Address, r[8].Error?.Kind);
        Assert.Equal(2, peer.Sums);
        Assert.Equal(0, peer.Reads);
        Assert.Equal(5, peer.Created);
        Assert.Equal(PlcConnectionState.Communicating, client.State);
    }

    [Fact]
    public async Task Handle_and_sum_limits()
    {
        await using var peer = new AdsPeer();
        await using var client = new BeckhoffClient(Options(peer) with { MaxHandles = 2, MaxSumCommands = 1 });
        await client.ConnectAsync();
        var results = (await client.ReadManyAsync([Count, Count, Serial, Enabled])).Results;
        Assert.Equal(2, peer.Reads);
        Assert.Equal(0, peer.Sums);
        Assert.Equal(2, peer.Created);
        Assert.Equal(PlcErrorKind.Capacity, results[3].Error?.Kind);
        await Assert.ThrowsAsync<PlcException>(() => client.ReadManyAsync(Enumerable.Repeat(Count, 257).ToArray()));
        await client.ReconnectAsync();
        Assert.True((await client.ReadAsync<bool>(Enabled)).GetValueOrThrow());
        Assert.Equal(2, peer.Released);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Reject_bad_payload_and_drop_session(int problem)
    {
        await using var peer = new AdsPeer { ShortRead = problem == 0, ShortSum = problem == 1, BadBool = problem == 2 };
        await using var client = new BeckhoffClient(Options(peer));
        await client.ConnectAsync();
        PlcError? error = problem switch
        {
            0 => (await client.ReadAsync<int>(Count)).Error,
            1 => (await client.ReadManyAsync([Count, Enabled])).Results[0].Error,
            _ => (await client.ReadAsync<bool>(Enabled)).Error
        };
        Assert.Equal(PlcErrorKind.Frame, error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Read_retry_recreates_handles(bool drop)
    {
        await using var peer = new AdsPeer { DropRead = drop, StaleRead = !drop };
        await using var client = new BeckhoffClient(Options(peer) with { ReadRetries = 1 });
        await client.ConnectAsync();
        Assert.Equal(42, (await client.ReadAsync<int>(Count)).GetValueOrThrow());
        Assert.Equal(2, peer.Created);
        Assert.Equal(2, peer.Sessions);
        Assert.Equal(2, peer.Reads);
    }

    [Fact]
    public async Task Rejected_write_keeps_connection_and_does_not_change_value()
    {
        await using var peer = new AdsPeer { RejectWrite = true };
        await using var client = new BeckhoffClient(Options(peer));
        await client.ConnectAsync();
        var result = await client.WriteAsync(Count, 2);
        Assert.Equal(PlcWriteOutcome.Rejected, result.Outcome);
        Assert.Equal(0x704u, result.Error?.NativeCode);
        Assert.Equal(42, (await client.ReadAsync<int>(Count)).GetValueOrThrow());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task No_replay_after_missing_write_reply(bool drop)
    {
        await using var peer = new AdsPeer { DropWrite = drop, StallWrite = !drop };
        await using var client = new BeckhoffClient(Options(peer) with
        {
            ReadRetries = 2,
            TransactionTimeout = TimeSpan.FromMilliseconds(800)
        });
        await client.ConnectAsync();
        var result = await client.WriteAsync(Count, 49);
        Assert.Equal(PlcWriteOutcome.Unknown, result.Outcome);
        if (!drop) Assert.Equal(PlcErrorKind.Timeout, result.Error?.Kind);
        Assert.Equal(1, peer.Writes);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        await client.ConnectAsync();
        Assert.Equal(49, (await client.ReadAsync<int>(Count)).GetValueOrThrow());
        Assert.Equal(1, peer.Writes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancel_or_dispose_pending_read(bool dispose)
    {
        await using var peer = new AdsPeer { StallRead = true };
        await using var client = new BeckhoffClient(Options(peer) with { MaxPending = 1 });
        await client.ConnectAsync();
        using var cts = new CancellationTokenSource();
        var read = client.ReadAsync<int>(Count, cts.Token);
        await peer.Reading.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(PlcErrorKind.Capacity, (await client.ReadAsync<int>(Count)).Error?.Kind);
        if (dispose) await client.DisposeAsync();
        else await cts.CancelAsync();
        Assert.Equal(PlcErrorKind.Cancelled, (await read).Error?.Kind);
        Assert.Equal(dispose ? PlcConnectionState.Disposed : PlcConnectionState.Disconnected, client.State);
    }

    [Fact]
    public async Task Restore_watch_on_new_session_and_remove_without_losing_cached_handle()
    {
        await using var peer = new AdsPeer();
        await using var client = new BeckhoffClient(Options(peer) with { MaxSubscriptions = 1 });
        await client.ConnectAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        await using var watch = await client.WatchAsync(Count);
        await Assert.ThrowsAsync<PlcException>(() => client.WatchAsync(Count));
        for (int i = 1; i <= 2; i++)
        {
            if (i == 2)
            {
                await client.ReconnectAsync();
                var gap = await watch.Values.ReadAsync(timeout.Token);
                Assert.Equal(PlcQuality.Uncertain, gap.Quality);
                Assert.Equal(1, watch.Gaps);
            }
            Assert.True((await client.WriteAsync(Count, i)).IsSuccess);
            var sample = await watch.Values.ReadAsync(timeout.Token);
            Assert.Equal(i, sample.GetValueOrThrow());
            Assert.Equal(TimestampSource.Device, sample.TimestampSource);
            Assert.Equal(AdsPeer.DeviceTime, sample.TimestampUtc);
            Assert.Equal(TimeSpan.Zero, sample.TimestampUtc.Offset);
        }
        await watch.DisposeAsync();
        await watch.DisposeAsync();
        Assert.Equal(2, peer.Removed);
        Assert.Equal(2, peer.Added);
        Assert.Equal(2, peer.Created);
        Assert.Equal(2, (await client.ReadAsync<int>(Count)).GetValueOrThrow());
        await client.DisconnectAsync();
        Assert.Equal(2, peer.Released);
        Assert.True(watch.Values.Completion.IsCompleted);
    }

    [Fact]
    public async Task Cancellation_after_dispatch_leaves_a_single_unknown_write()
    {
        await using var peer = new AdsPeer { StallWrite = true };
        await using var client = new BeckhoffClient(Options(peer) with { ReadRetries = 2 });
        await client.ConnectAsync();
        using var cts = new CancellationTokenSource();
        var writing = client.WriteAsync(Count, 77, cts.Token);
        await peer.Writing.Task.WaitAsync(TimeSpan.FromSeconds(4));
        await cts.CancelAsync();
        var outcome = await writing;
        Assert.Equal(PlcWriteOutcome.Unknown, outcome.Outcome);
        Assert.Equal(PlcErrorKind.Cancelled, outcome.Error?.Kind);
        await client.ConnectAsync();
        Assert.Equal(77, (await client.ReadAsync<int>(Count)).GetValueOrThrow());
        Assert.Equal(1, peer.Writes);
    }

    [Fact]
    public async Task Slow_observer_drops_oldest_and_tracks_the_loss()
    {
        await using var peer = new AdsPeer();
        await using var client = new BeckhoffClient(Options(peer));
        await client.ConnectAsync();
        await using var watch = await client.WatchAsync(Count, capacity: 1);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        for (int i = 0; i < 4; i++)
            Assert.True((await client.WriteAsync(Count, i)).IsSuccess);
        while (watch.Dropped < 3) await Task.Delay(10, timeout.Token);
        Assert.Equal(3, (await watch.Values.ReadAsync(timeout.Token)).GetValueOrThrow());
        Assert.Equal(3, watch.Dropped);
        await client.DisposeAsync();
        Assert.Equal(PlcQuality.Uncertain, (await watch.Values.ReadAsync(timeout.Token)).Quality);
        await watch.Values.Completion.WaitAsync(timeout.Token);
        Assert.Equal(1, peer.Removed);
        Assert.Equal(1, peer.Released);
    }

    [Fact]
    public async Task Symbol_version_change_marks_a_gap_and_requires_fresh_metadata()
    {
        await using var peer = new AdsPeer { VersionChange = true };
        await using var client = new BeckhoffClient(Options(peer));
        await client.ConnectAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        await using var watch = await client.WatchAsync(Count);
        await client.ReadAsync<int>(Count);
        Assert.Equal(PlcQuality.Uncertain, (await watch.Values.ReadAsync(timeout.Token)).Quality);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        await client.ConnectAsync();
        Assert.Equal(2, peer.Created);
        Assert.Equal(2, peer.Metadata);
        Assert.Equal(1, watch.Gaps);
    }
}
