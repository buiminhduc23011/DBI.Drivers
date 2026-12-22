using System.Threading.Channels;

namespace DBI.Drivers.Core.Transport;

/// <summary>One request and its response. All reads and writes share a single deadline.</summary>
public sealed class WireExchange
{
    readonly Stream _stream;
    readonly ChannelWriter<PlcTraffic>? _traffic;
    readonly TimeProvider _clock;
    readonly long _started;

    internal WireExchange(long id, Stream stream, CancellationToken token, TimeProvider clock, ChannelWriter<PlcTraffic>? traffic)
    {
        RequestId = id;
        _stream = stream;
        CancellationToken = token;
        _clock = clock;
        _started = clock.GetTimestamp();
        _traffic = traffic;
    }

    public long RequestId { get; }
    public CancellationToken CancellationToken { get; }
    internal bool Started { get; private set; }

    public async ValueTask SendAsync(ReadOnlyMemory<byte> request)
    {
        CancellationToken.ThrowIfCancellationRequested();
        Started = true;
        await _stream.WriteAsync(request, CancellationToken).ConfigureAwait(false);
        Report(TrafficDirection.Transmit, request.Length);
    }

    public async ValueTask ReadExactlyAsync(Memory<byte> destination)
    {
        while (destination.Length != 0)
        {
            int count = await ReceiveAsync(destination).ConfigureAwait(false);
            destination = destination[count..];
        }
    }

    public async ValueTask<int> ReceiveAsync(Memory<byte> destination)
    {
        if (destination.IsEmpty) throw new ArgumentException("Empty read buffer.", nameof(destination));
        int read = await _stream.ReadAsync(destination, CancellationToken).ConfigureAwait(false);
        if (read == 0) throw new EndOfStreamException("Peer closed the connection.");
        Report(TrafficDirection.Receive, read);
        return read;
    }

    /// <summary>Reads one bounded response. Extra data is invalid on a non-pipelined line protocol.</summary>
    public async ValueTask<byte[]> ReadLineAsync(int maxBytes, ReadOnlyMemory<byte> terminator)
    {
        if (maxBytes is < 1 or > 65536 || terminator.IsEmpty || terminator.Length > maxBytes)
            throw new ArgumentOutOfRangeException(nameof(maxBytes));
        var line = new byte[maxBytes];
        int offset = 0;
        while (offset < maxBytes)
        {
            int start = Math.Max(0, offset - terminator.Length + 1);
            offset += await ReceiveAsync(line.AsMemory(offset)).ConfigureAwait(false);
            int i = line.AsSpan(start, offset - start).IndexOf(terminator.Span);
            if (i < 0) continue;
            int end = start + i;
            if (end + terminator.Length != offset) throw PlcException.Frame("Unexpected bytes after line terminator.");
            return line[..end];
        }
        throw PlcException.Frame("Missing terminator or oversized line.");
    }

    internal void Complete(PlcError? error) => Report(TrafficDirection.Completed, 0, error);

    void Report(TrafficDirection direction, int bytes, PlcError? error = null)
        => _traffic?.TryWrite(new(RequestId, direction, bytes, _clock.GetElapsedTime(_started), error));
}
