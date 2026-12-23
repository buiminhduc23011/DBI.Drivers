using System.Net.Sockets;
using System.Threading.Channels;

namespace DBI.Drivers.Core.Transport;

/// <summary>Optional protocol negotiation and best-effort orderly shutdown, both inside the session gate.</summary>
public sealed record WireSessionProtocol(Func<WireExchange, Task> NegotiateAsync,
    Func<WireExchange, Task>? ShutdownAsync = null);

/// <summary>A single outstanding operation, explicit connect, bounded admission and read-only recovery.</summary>
public sealed class WireSession : IAsyncDisposable, IPlcTrafficSource
{
    readonly PlcSessionOptions _options;
    readonly WireSessionProtocol? _protocol;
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

    public WireSession(PlcSessionOptions options, PlcSessionServices? services = null)
        : this(options, services, null) { }

    public WireSession(PlcSessionOptions options, PlcSessionServices? services, WireSessionProtocol? protocol)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (protocol != null) ArgumentNullException.ThrowIfNull(protocol.NegotiateAsync);
        _protocol = protocol;
        options.Validate();
        _options = options;
        services ??= new();
        Clock = services.Clock ?? throw new ArgumentNullException(nameof(services.Clock));
        _open = services.OpenStream ?? (options switch
        {
            PlcConnectionOptions network => ct => OpenTcpAsync(network, ct),
            PlcStreamOptions stream => stream.OpenStream,
            _ => throw new ArgumentException("Missing transport factory.", nameof(options))
        });
        if (services.TrafficCapacity is < 0 or > 65536) throw new ArgumentOutOfRangeException(nameof(services.TrafficCapacity));
        if (services.TrafficCapacity > 0)
            _traffic = Channel.CreateBounded<PlcTraffic>(new BoundedChannelOptions(services.TrafficCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                AllowSynchronousContinuations = false
            });
    }

    static async ValueTask<Stream> OpenTcpAsync(PlcConnectionOptions options, CancellationToken ct)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(options.Host, options.Port, ct).ConfigureAwait(false);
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
            using var timer = new CancellationTokenSource(_options.ConnectTimeout, Clock);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, timer.Token);
            try
            {
                await _serial.WaitAsync(deadline.Token).ConfigureAwait(false);
                try
                {
                    deadline.Token.ThrowIfCancellationRequested();
                    if (_stream is null) await OpenAsync(deadline.Token).ConfigureAwait(false);
                }
                finally { _serial.Release(); }
            }
            catch (OperationCanceledException ex) when (!lifetime.IsCancellationRequested && timer.IsCancellationRequested)
            {
                throw AsPlcException(ex, lifetime.Token, timer.Token, false);
            }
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
            if (_protocol != null)
            {
                await ProtocolAsync(_protocol.NegotiateAsync, stop.Token).ConfigureAwait(false);
                stop.Token.ThrowIfCancellationRequested();
            }
            _state = _protocol == null ? PlcConnectionState.Open : PlcConnectionState.Communicating;
        }
        catch (Exception ex)
        {
            Drop();
            token.ThrowIfCancellationRequested();
            throw AsPlcException(ex, token, timeout.Token, false);
        }
    }

    async Task ProtocolAsync(Func<WireExchange, Task> operation, CancellationToken ct)
    {
        var io = new WireExchange(++_nextId, _stream!, ct, Clock, _traffic?.Writer);
        using var abort = ct.UnsafeRegister(static stream =>
        {
            try { ((Stream)stream!).Dispose(); }
            catch (IOException) { }
        }, _stream);
        try
        {
            await operation(io).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            io.Complete(null);
        }
        catch (Exception ex)
        {
            io.Complete(AsPlcException(ex, _lifetime.Token, ct, false).Error);
            throw;
        }
    }

    public async Task<T> ExchangeAsync<T>(bool write, Func<WireExchange, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        using var lifetime = Enter(cancellationToken);
        try
        {
            long started = Clock.GetTimestamp();
            using var total = new CancellationTokenSource(_options.TransactionTimeout, Clock);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, total.Token);
            var ct = deadline.Token;
            try
            {
                await _serial.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    ct.ThrowIfCancellationRequested();
                    if (_stream is null) throw new PlcException(new(PlcErrorKind.Disconnected, "Call ConnectAsync first."));
                    int retries = write ? 0 : _options.ReadRetries;
                    for (int attempt = 0; ; attempt++)
                    {
                        try
                        {
                            ct.ThrowIfCancellationRequested();
                            if (_stream is null) await OpenAsync(ct).ConfigureAwait(false);
                            var remaining = _options.TransactionTimeout - Clock.GetElapsedTime(started);
                            if (remaining <= TimeSpan.Zero)
                                throw new PlcException(new(PlcErrorKind.Timeout, "Session deadline expired before send."));
                            // Share one budget across retries. Reserve time for another read after
                            // packet loss while leaving the entire budget to a write or the last read.
                            using var slice = attempt < retries
                                ? new CancellationTokenSource(remaining / (retries - attempt + 1), Clock) : null;
                            using var bounded = slice == null ? null :
                                CancellationTokenSource.CreateLinkedTokenSource(total.Token, slice.Token);
                            return await AttemptAsync(write, operation, lifetime.Token, bounded?.Token ?? total.Token).ConfigureAwait(false);
                        }
                        catch (PlcException ex) when (!ct.IsCancellationRequested && attempt < retries &&
                            ex.Error.Kind is PlcErrorKind.Transport or PlcErrorKind.Timeout)
                        {
                            await Task.Delay(_options.RetryDelay * (attempt + 1), Clock, ct).ConfigureAwait(false);
                        }
                    }
                }
                finally { _serial.Release(); }
            }
            catch (OperationCanceledException ex) when (!lifetime.IsCancellationRequested && total.IsCancellationRequested)
            {
                throw AsPlcException(ex, lifetime.Token, total.Token, false);
            }
        }
        finally { Leave(); }
    }

    async Task<T> AttemptAsync<T>(bool write, Func<WireExchange, Task<T>> operation, CancellationToken lifetime,
        CancellationToken timeout)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(timeout, lifetime);
        // Some serial drivers ignore the cancellation token passed to ReadAsync. Close the owned
        // stream on cancellation so the next operation cannot consume a delayed serial reply.
        using var abort = _options is PlcStreamOptions ? deadline.Token.UnsafeRegister(static stream =>
        {
            try { ((Stream)stream!).Dispose(); }
            catch (IOException) { }
        }, _stream) : default;
        var io = new WireExchange(++_nextId, _stream!, deadline.Token, Clock, _traffic?.Writer);
        try
        {
            var value = await operation(io).ConfigureAwait(false);
            abort.Dispose();
            deadline.Token.ThrowIfCancellationRequested();
            _state = PlcConnectionState.Communicating;
            io.Complete(null);
            return value;
        }
        catch (PlcException ex) when (ex.Error.Kind == PlcErrorKind.Device)
        {
            abort.Dispose();
            if (_options is PlcStreamOptions && deadline.IsCancellationRequested) Drop();
            else _state = PlcConnectionState.Communicating;
            io.Complete(ex.Error);
            throw;
        }
        catch (Exception ex)
        {
            abort.Dispose();
            var failure = AsPlcException(ex, lifetime, timeout, write && io.Started);
            if (io.Started || _options is PlcStreamOptions || failure.Error.Kind is PlcErrorKind.Frame or PlcErrorKind.Transport) Drop();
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
                // Never send a protocol close on an incomplete stream or while there is a pending response.
                if (_stream != null && _protocol?.ShutdownAsync is { } shutdown)
                {
                    using var timer = new CancellationTokenSource(_options.TransactionTimeout, Clock);
                    using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct, timer.Token);
                    try { await ProtocolAsync(shutdown, stop.Token).ConfigureAwait(false); }
                    catch (Exception) { /* Best effort. Failure was reported on the diagnostics channel. */ }
                }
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
