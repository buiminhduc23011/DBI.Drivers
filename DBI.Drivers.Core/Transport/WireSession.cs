using System.Net.Sockets;
using System.Threading.Channels;

namespace DBI.Drivers.Core.Transport;

/// <summary>A single outstanding operation, explicit connect, bounded admission and read-only recovery.</summary>
public sealed class WireSession : IAsyncDisposable, IPlcTrafficSource
{
    readonly PlcConnectionOptions _options;
    readonly Func<CancellationToken, ValueTask<Stream>> _open;
    readonly Channel<PlcTraffic>? _traffic;
    readonly SemaphoreSlim _serial = new(1);
    readonly SemaphoreSlim _close = new(1);
    readonly object _lifecycle = new();
    CancellationTokenSource _lifetime = new();
    volatile PlcConnectionState _state;
    Stream? _stream;
    long _nextId;
    bool _closing;
    int _pending;

    public TimeProvider Clock { get; }
    public PlcConnectionState State => _state;
    public ChannelReader<PlcTraffic>? Traffic => _traffic?.Reader;

    public WireSession(PlcConnectionOptions options, PlcSessionServices? services = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _options = options;
        services ??= new();
        Clock = services.Clock ?? throw new ArgumentNullException(nameof(services.Clock));
        _open = services.OpenStream ?? OpenTcpAsync;
        if (services.TrafficCapacity is < 0 or > 65536) throw new ArgumentOutOfRangeException(nameof(services.TrafficCapacity));
        if (services.TrafficCapacity > 0)
            _traffic = Channel.CreateBounded<PlcTraffic>(new BoundedChannelOptions(services.TrafficCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                AllowSynchronousContinuations = false
            });
    }

    async ValueTask<Stream> OpenTcpAsync(CancellationToken ct)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(_options.Host, _options.Port, ct).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    CancellationTokenSource Enter(CancellationToken ct)
    {
        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(_state == PlcConnectionState.Disposed, this);
            if (_closing) throw new PlcException(new(PlcErrorKind.Disconnected, "Session is closing."));
            if (_pending >= _options.MaxPending) throw PlcException.Capacity("Session queue is full.");
            var stop = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, ct);
            _pending++;
            return stop;
        }
    }

    void Leave()
    {
        lock (_lifecycle) _pending--;
    }

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        using var lifetime = Enter(cancellationToken);
        try
        {
            await _serial.WaitAsync(lifetime.Token).ConfigureAwait(false);
            try
            {
                if (_stream is null) await OpenAsync(lifetime.Token).ConfigureAwait(false);
            }
            finally { _serial.Release(); }
        }
        finally { Leave(); }
    }

    async Task OpenAsync(CancellationToken token)
    {
        using var timeout = new CancellationTokenSource(_options.ConnectTimeout, Clock);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        try
        {
            _stream = await _open(stop.Token).ConfigureAwait(false);
            stop.Token.ThrowIfCancellationRequested();
            if (!_stream.CanRead || !_stream.CanWrite) throw new IOException("Duplex stream required.");
            _state = PlcConnectionState.Open;
        }
        catch (Exception ex)
        {
            Drop();
            token.ThrowIfCancellationRequested();
            throw AsPlcException(ex, token, timeout.Token, false);
        }
    }

    public async Task<T> ExchangeAsync<T>(bool write, Func<WireExchange, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        using var lifetime = Enter(cancellationToken);
        try
        {
            await _serial.WaitAsync(lifetime.Token).ConfigureAwait(false);
            try
            {
                if (_stream is null) throw new PlcException(new(PlcErrorKind.Disconnected, "Call ConnectAsync first."));
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        if (_stream is null) await OpenAsync(lifetime.Token).ConfigureAwait(false);
                        return await AttemptAsync(write, operation, lifetime.Token).ConfigureAwait(false);
                    }
                    catch (PlcException ex) when (!write && attempt < _options.ReadRetries &&
                        ex.Error.Kind is PlcErrorKind.Transport or PlcErrorKind.Timeout)
                    {
                        await Task.Delay(_options.RetryDelay * (attempt + 1), Clock, lifetime.Token).ConfigureAwait(false);
                    }
                }
            }
            finally { _serial.Release(); }
        }
        finally { Leave(); }
    }

    async Task<T> AttemptAsync<T>(bool write, Func<WireExchange, Task<T>> operation, CancellationToken lifetime)
    {
        using var timer = new CancellationTokenSource(_options.TransactionTimeout, Clock);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(timer.Token, lifetime);
        var io = new WireExchange(++_nextId, _stream!, deadline.Token, Clock, _traffic?.Writer);
        try
        {
            var value = await operation(io).ConfigureAwait(false);
            _state = PlcConnectionState.Communicating;
            io.Complete(null);
            return value;
        }
        catch (PlcException ex) when (ex.Error.Kind == PlcErrorKind.Device)
        {
            _state = PlcConnectionState.Communicating;
            io.Complete(ex.Error);
            throw;
        }
        catch (Exception ex)
        {
            var failure = AsPlcException(ex, lifetime, timer.Token, write && io.Started);
            if (io.Started || failure.Error.Kind is PlcErrorKind.Frame or PlcErrorKind.Transport) Drop();
            io.Complete(failure.Error);
            throw failure;
        }
    }

    static PlcException AsPlcException(Exception ex, CancellationToken lifetime, CancellationToken deadline, bool uncertain)
    {
        PlcError error = ex switch
        {
            PlcException p => p.Error,
            // Windows may report an aborted socket read as IOException instead of OperationCanceledException.
            IOException or SocketException or ObjectDisposedException or OperationCanceledException when lifetime.IsCancellationRequested
                => new(PlcErrorKind.Cancelled, "Operation cancelled."),
            IOException or SocketException or ObjectDisposedException when deadline.IsCancellationRequested
                => new(PlcErrorKind.Timeout, "Deadline expired."),
            OperationCanceledException or TimeoutException => new(PlcErrorKind.Timeout, "Deadline expired."),
            SocketException s => new(PlcErrorKind.Transport, "Socket error.", (uint)s.SocketErrorCode),
            IOException or ObjectDisposedException => new(PlcErrorKind.Transport, "Transport closed or failed."),
            _ => new(PlcErrorKind.Frame, "Protocol operation failed.")
        };
        return new PlcException(error, uncertain, ex);
    }

    void Drop()
    {
        _state = PlcConnectionState.Disconnected;
        var previous = _stream;
        _stream = null;
        try { previous?.Dispose(); }
        catch (IOException) { /* This stream will never be reused. */ }
    }

    public Task DisconnectAsync(CancellationToken cancellationToken = default) => CloseAsync(false, cancellationToken);
    public ValueTask DisposeAsync() => new(CloseAsync(true, default));

    async Task CloseAsync(bool dispose, CancellationToken ct)
    {
        await _close.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            lock (_lifecycle)
            {
                if (_state == PlcConnectionState.Disposed) return;
                _closing = true;
            }
            await _lifetime.CancelAsync().ConfigureAwait(false);
            await _serial.WaitAsync().ConfigureAwait(false);
            try
            {
                Drop();
                lock (_lifecycle)
                {
                    _lifetime.Dispose();
                    if (dispose)
                    {
                        _state = PlcConnectionState.Disposed;
                        _traffic?.Writer.TryComplete();
                    }
                    else _lifetime = new();
                    _closing = false;
                }
            }
            finally { _serial.Release(); }
        }
        finally { _close.Release(); }
    }
}
