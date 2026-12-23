using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;

namespace DBI.Drivers.Tests.Unit;

public sealed class WireDeadlineTests
{
    [Fact]
    public async Task Queue_wait_is_in_connect_budget_and_leaves_the_active_stream_intact()
    {
        var observing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var session = new WireSession(new PlcStreamOptions(_ => ValueTask.FromResult<Stream>(new MemoryStream()))
        {
            ConnectTimeout = TimeSpan.FromMilliseconds(150), TransactionTimeout = TimeSpan.FromSeconds(5)
        });
        await session.ConnectAsync();
        var active = session.ExchangeAsync(false, async io =>
        {
            observing.SetResult();
            await released.Task.WaitAsync(io.CancellationToken);
            return 42;
        });
        try
        {
            await observing.Task.WaitAsync(TimeSpan.FromSeconds(2));
            var timedOut = await Assert.ThrowsAsync<PlcException>(() => session.ConnectAsync().WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.Equal(PlcErrorKind.Timeout, timedOut.Error.Kind);
            Assert.False(timedOut.WriteMayHaveExecuted);
            Assert.Equal(PlcConnectionState.Open, session.State);
        }
        finally { released.TrySetResult(); }
        Assert.Equal(42, await active);
    }

    [Theory]
    [InlineData("delay")]
    [InlineData("reconnect")]
    [InlineData("receive")]
    public async Task One_read_deadline_includes_backoff_reopen_and_all_attempts(string phase)
    {
        int opened = 0, sent = 0;
        var options = new PlcStreamOptions(async ct =>
        {
            if (++opened > 1 && phase == "reconnect") await Task.Delay(TimeSpan.FromSeconds(10), ct);
            return new MemoryStream();
        })
        {
            TransactionTimeout = TimeSpan.FromMilliseconds(600), ConnectTimeout = TimeSpan.FromSeconds(10),
            ReadRetries = 3, RetryDelay = TimeSpan.FromMilliseconds(phase == "delay" ? 4000 : 1)
        };
        await using var session = new WireSession(options);
        await session.ConnectAsync();
        var operation = session.ExchangeAsync<int>(false, async io =>
        {
            await io.SendAsync(new byte[] { 42 });
            Interlocked.Increment(ref sent);
            if (phase == "receive") await Task.Delay(TimeSpan.FromSeconds(6), io.CancellationToken);
            throw new EndOfStreamException();
        });
        var error = await Assert.ThrowsAsync<PlcException>(() => operation.WaitAsync(TimeSpan.FromMilliseconds(1800)));
        Assert.Equal(PlcErrorKind.Timeout, error.Error.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, session.State);
        Assert.Equal(phase == "delay" ? 1 : phase == "reconnect" ? 2 : 4, opened);
        Assert.Equal(phase == "receive" ? 4 : 1, sent);
        Assert.False(error.WriteMayHaveExecuted);
    }

    [Fact]
    public async Task Queued_write_expiring_before_admission_is_never_dispatched()
    {
        var active = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new PlcStreamOptions(async ct =>
        {
            active.SetResult();
            await release.Task.WaitAsync(ct);
            return new MemoryStream();
        }) { TransactionTimeout = TimeSpan.FromMilliseconds(175) };
        await using var session = new WireSession(options);
        var opening = session.ConnectAsync();
        int sent = 0;
        try
        {
            await active.Task.WaitAsync(TimeSpan.FromSeconds(2));
            var write = session.ExchangeAsync(true, async io =>
            {
                sent++;
                await io.SendAsync(new byte[] { 1 });
                return true;
            });
            var ex = await Assert.ThrowsAsync<PlcException>(() => write.WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.Equal(PlcErrorKind.Timeout, ex.Error.Kind);
            Assert.False(ex.WriteMayHaveExecuted);
        }
        finally { release.TrySetResult(); }
        await opening;
        Assert.Equal(0, sent);
        Assert.Equal(PlcConnectionState.Open, session.State);
    }

    [Fact]
    public async Task A_late_result_cannot_confirm_a_timed_out_write()
    {
        int sends = 0;
        var conn = new PlcConnectionOptions("127.0.0.1", 1234) { TransactionTimeout = TimeSpan.FromMilliseconds(100) };
        await using var session = new WireSession(conn, new() { OpenStream = _ => ValueTask.FromResult<Stream>(new MemoryStream()) });
        await session.ConnectAsync();
        var result = await Assert.ThrowsAsync<PlcException>(() => session.ExchangeAsync(true, async io =>
        {
            await io.SendAsync(new byte[] { 1 });
            sends++;
            try { await Task.Delay(Timeout.InfiniteTimeSpan, io.CancellationToken); }
            catch (OperationCanceledException) { return true; }
            return false;
        }));
        Assert.Equal(1, sends);
        Assert.True(result.WriteMayHaveExecuted);
        Assert.Equal(PlcErrorKind.Timeout, result.Error.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, session.State);
    }
}
