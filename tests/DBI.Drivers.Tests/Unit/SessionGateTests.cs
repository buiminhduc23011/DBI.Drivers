using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;

namespace DBI.Drivers.Tests.Unit;

public sealed class SessionGateTests
{
    static readonly TimeSpan Long = TimeSpan.FromSeconds(5);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Closing_cancels_running_and_queued_before_cleanup(bool dispose)
    {
        var gate = new SessionGate(2, TimeProvider.System);
        var first = gate.RunAsync(async ct => { await Task.Delay(Timeout.Infinite, ct); return 1; }, Long);
        var queued = gate.RunAsync(_ => Task.FromResult(2), Long);
        var full = await Assert.ThrowsAsync<PlcException>(() => gate.RunAsync(_ => Task.FromResult(3), Long));
        Assert.Equal(PlcErrorKind.Capacity, full.Error.Kind);
        int calls = 0;
        Task Release() { calls++; return Task.CompletedTask; }
        await gate.CloseAsync(dispose, Release).WaitAsync(Long);
        foreach (var task in new[] { first, queued })
            Assert.Equal(PlcErrorKind.Cancelled, (await Assert.ThrowsAsync<PlcException>(() => task)).Error.Kind);
        Assert.Equal(dispose, gate.IsDisposed);
        if (!dispose) Assert.Equal(42, await gate.RunAsync(_ => Task.FromResult(42), Long));
        await Task.WhenAll(gate.CloseAsync(true, Release), gate.CloseAsync(true, Release));
        Assert.Equal(dispose ? 1 : 2, calls);
        Assert.Equal(PlcErrorKind.Disposed, (await Assert.ThrowsAsync<PlcException>(() =>
            gate.RunAsync(_ => Task.FromResult(0), Long))).Error.Kind);
    }

    [Fact]
    public async Task Deadline_includes_queue_and_cleanup_errors_do_not_leave_gate_held()
    {
        var gate = new SessionGate(2, TimeProvider.System);
        var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = gate.RunAsync(ct => done.Task.WaitAsync(ct), Long);
        var error = await Assert.ThrowsAsync<PlcException>(() =>
            gate.RunAsync(_ => Task.FromResult(0), TimeSpan.FromMilliseconds(40)));
        Assert.Equal(PlcErrorKind.Timeout, error.Error.Kind);
        done.SetResult(9);
        Assert.Equal(9, await first);
        await Assert.ThrowsAsync<IOException>(() => gate.CloseAsync(false, () => throw new IOException()));
        Assert.Equal(7, await gate.RunAsync(_ => Task.FromResult(7), Long));
        await gate.CloseAsync(true, () => Task.CompletedTask);
    }
}
