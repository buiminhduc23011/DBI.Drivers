using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;

namespace DBI.Drivers.Tests.Unit;

public class StreamSessionTests
{
    sealed class BlockingStream : MemoryStream
    {
        readonly TaskCompletionSource<int> _end = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Reading { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Reading.TrySetResult();
            return new(_end.Task); // A blocking serial driver may ignore the token.
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _end.TrySetException(new ObjectDisposedException(nameof(BlockingStream)));
            base.Dispose(disposing);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Deadline_or_cancel_disposes_non_cooperative_stream_and_reconnect_opens_a_fresh_one(bool cancel)
    {
        var stream = new BlockingStream();
        int attempts = 0;
        await using var session = new WireSession(new PlcStreamOptions(_ =>
            ValueTask.FromResult<Stream>(++attempts == 1 ? stream : new MemoryStream()))
        {
            TransactionTimeout = TimeSpan.FromMilliseconds(cancel ? 3000 : 150)
        });
        Assert.Equal(0, attempts);
        await session.ConnectAsync();
        using var cts = new CancellationTokenSource();
        var operation = session.ExchangeAsync(true, async io =>
        {
            await io.SendAsync(new byte[] { 1, 2, 3 });
            return await io.ReceiveAsync(new byte[4]);
        }, cts.Token);
        await stream.Reading.Task.WaitAsync(TimeSpan.FromSeconds(2));
        if (cancel) await cts.CancelAsync();
        var error = await Assert.ThrowsAsync<PlcException>(() => operation.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.True(error.WriteMayHaveExecuted);
        Assert.Equal(cancel ? PlcErrorKind.Cancelled : PlcErrorKind.Timeout, error.Error.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, session.State);
        Assert.False(stream.CanRead);
        await session.ConnectAsync();
        Assert.Equal(2, attempts);
        Assert.Equal(PlcConnectionState.Open, session.State);
    }
}
