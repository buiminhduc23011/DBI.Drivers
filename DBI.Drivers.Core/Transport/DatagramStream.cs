using System.Net.Sockets;

namespace DBI.Drivers.Core.Transport;

/// <summary>Connected UDP socket. Each ReadAsync receives exactly one datagram into a caller-sized buffer.</summary>
public sealed class DatagramStream : Stream
{
    Socket _socket;
    readonly bool _rotate;
    bool _sent;
    bool _disposed;

    DatagramStream(Socket socket, bool rotate) => (_socket, _rotate) = (socket, rotate);

    public static async ValueTask<Stream> OpenAsync(PlcConnectionOptions endpoint, bool rotateSourcePort,
        CancellationToken cancellationToken)
    {
        endpoint.Validate();
        var socket = new Socket(SocketType.Dgram, ProtocolType.Udp);
        try
        {
            await socket.ConnectAsync(endpoint.Host, endpoint.Port, cancellationToken).ConfigureAwait(false);
            return new DatagramStream(socket, rotateSourcePort);
        }
        catch { socket.Dispose(); throw; }
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_rotate && _sent)
        {
            // Allocate the next port before retiring the last one. The kernel also filters remote address and port.
            var next = new Socket(SocketType.Dgram, ProtocolType.Udp);
            try { await next.ConnectAsync(_socket.RemoteEndPoint!, cancellationToken).ConfigureAwait(false); }
            catch { next.Dispose(); throw; }
            _socket.Dispose();
            _socket = next;
        }
        _sent = true;
        if (await _socket.SendAsync(buffer, SocketFlags.None, cancellationToken).ConfigureAwait(false) != buffer.Length)
            throw new IOException("Incomplete datagram send.");
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        try
        {
            int count = await _socket.ReceiveAsync(buffer, SocketFlags.None, cancellationToken).ConfigureAwait(false);
            // Callers reserve one extra byte so that truncation is detectable on all platforms.
            if (count == 0 || count == buffer.Length) throw PlcException.Frame("Empty or oversized datagram.");
            return count;
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.MessageSize)
        { throw PlcException.Frame("Oversized datagram."); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _disposed = true; _socket.Dispose(); }
        base.Dispose(disposing);
    }

    public override bool CanRead => !_disposed;
    public override bool CanWrite => !_disposed;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("Use asynchronous datagram I/O.");
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException("Use asynchronous datagram I/O.");
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
