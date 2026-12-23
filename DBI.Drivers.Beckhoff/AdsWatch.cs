using System.Threading.Channels;
using DBI.Drivers.Core;

namespace DBI.Drivers.Beckhoff;

public sealed class AdsWatch : IAsyncDisposable
{
    readonly BeckhoffClient _client;
    readonly Channel<PlcReadResult<object>> _values;
    bool _gap;
    volatile bool _stopped;
    int _lost;
    int _gaps;

    internal AdsWatch(BeckhoffClient client, AdsTag tag, int intervalMs, int capacity)
    {
        _client = client;
        Symbol = tag;
        IntervalMs = intervalMs;
        _values = Channel.CreateBounded<PlcReadResult<object>>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            AllowSynchronousContinuations = false
        }, _ => Interlocked.Increment(ref _lost));
    }

    internal AdsTag Symbol { get; }
    internal int IntervalMs { get; }
    internal uint? Handle { get; set; }
    internal bool Stopped => _stopped;
    public ChannelReader<PlcReadResult<object>> Values => _values.Reader;
    public int Dropped => Volatile.Read(ref _lost);
    public int Gaps => Volatile.Read(ref _gaps);

    internal void Activate() => _gap = false;

    internal void Receive(ReadOnlyMemory<byte> data, DateTimeOffset time)
    {
        if (_stopped || _gap) return;
        try
        {
            _values.Writer.TryWrite(new(Symbol.Tag.Id, Symbol.Decode(data.Span), PlcQuality.Good,
                null, time.ToUniversalTime(), TimestampSource.Device));
        }
        catch (PlcException ex) { Report(ex.Error, time.ToUniversalTime(), TimestampSource.Device); }
    }

    internal void Report(PlcError error, DateTimeOffset time, TimestampSource source = TimestampSource.Client) =>
        _values.Writer.TryWrite(new(Symbol.Tag.Id, null, PlcQuality.Bad, error, time, source));

    internal void Gap(DateTimeOffset now)
    {
        if (_gap || _stopped) return;
        _gap = true;
        Interlocked.Increment(ref _gaps);
        _values.Writer.TryWrite(new(Symbol.Tag.Id, null, PlcQuality.Uncertain,
            new(PlcErrorKind.Disconnected, "ADS monitoring interrupted."), now));
    }

    internal void Complete()
    {
        _stopped = true;
        _values.Writer.TryComplete();
    }

    public ValueTask DisposeAsync() => _stopped ? ValueTask.CompletedTask : new(_client.RemoveAsync(this));
}
