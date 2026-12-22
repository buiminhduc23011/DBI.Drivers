using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;

namespace DBI.Drivers.Tests.Unit;

public class NegotiatedSessionTests
{
    [Fact]
    public async Task Negotiates_each_new_connection_and_only_closes_an_aligned_stream_once()
    {
        int opened = 0, started = 0, closes = 0;
        var options = new PlcStreamOptions(_ =>
        {
            opened++;
            return ValueTask.FromResult<Stream>(new MemoryStream());
        }) { ReadRetries = 1, RetryDelay = TimeSpan.FromMilliseconds(1) };
        var protocol = new WireSessionProtocol(async io =>
        {
            await io.SendAsync(new byte[] { 0x11 });
            started++;
        }, async io =>
        {
            await io.SendAsync(new byte[] { 0x22 });
            closes++;
        });
        await using var session = new WireSession(options, null, protocol);
        Assert.Equal(0, opened);
        await Task.WhenAll(session.ConnectAsync(), session.ConnectAsync());
        Assert.Equal(PlcConnectionState.Communicating, session.State);
        Assert.Equal(1, started);
        int attempts = 0;
        var value = await session.ExchangeAsync(false, async io =>
        {
            await io.SendAsync(new byte[] { 0x33 });
            if (attempts++ == 0) throw new EndOfStreamException();
            return 44;
        });
        Assert.Equal(44, value);
        Assert.Equal(2, opened);
        Assert.Equal(2, started);
        Assert.Equal(0, closes);
        await Task.WhenAll(session.DisconnectAsync(), session.DisconnectAsync());
        Assert.Equal(1, closes);
        await session.ConnectAsync();
        await session.DisposeAsync();
        await session.DisposeAsync();
        Assert.Equal(3, started);
        Assert.Equal(2, closes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handshake_and_shutdown_have_deadlines_and_dispose_the_transport(bool handshake)
    {
        var stream = new MemoryStream();
        var options = new PlcStreamOptions(_ => ValueTask.FromResult<Stream>(stream))
        {
            ConnectTimeout = TimeSpan.FromMilliseconds(100),
            TransactionTimeout = TimeSpan.FromMilliseconds(100)
        };
        Task Stall(WireExchange io) => Task.Delay(Timeout.InfiniteTimeSpan, io.CancellationToken);
        var protocol = new WireSessionProtocol(handshake ? Stall : _ => Task.CompletedTask, Stall);
        await using var session = new WireSession(options, new() { TrafficCapacity = 8 }, protocol);
        if (handshake)
        {
            var error = await Assert.ThrowsAsync<PlcException>(() => session.ConnectAsync().WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.Equal(PlcErrorKind.Timeout, error.Error.Kind);
            Assert.Equal(PlcConnectionState.Disconnected, session.State);
        }
        else await session.ConnectAsync();
        await session.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(stream.CanWrite);
        var events = new List<PlcTraffic>();
        await foreach (var item in session.Traffic!.ReadAllAsync()) events.Add(item);
        Assert.Equal(handshake ? 1 : 2, events.Count);
        Assert.NotNull(events[^1].Error);
    }
}
