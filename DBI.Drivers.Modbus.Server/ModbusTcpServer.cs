using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace DBI.Drivers.Modbus.Server;

public sealed record ModbusTcpServerOptions
{
    public IPAddress Address { get; init; } = IPAddress.Loopback;
    public int Port { get; init; }
    public byte UnitId { get; init; } = 1;
    public int MaxClients { get; init; } = 16;
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromMinutes(1);
    public TimeSpan FrameTimeout { get; init; } = TimeSpan.FromSeconds(3);
    public TimeProvider Clock { get; init; } = TimeProvider.System;
}

/// <summary>One configured unit, ordered responses per client, concurrent connections. Start explicitly.</summary>
public sealed class ModbusTcpServer : IAsyncDisposable
{
    readonly ModbusRequestProcessor _processor;
    readonly ModbusTcpServerOptions _options;
    readonly SemaphoreSlim _lifecycle = new(1);
    readonly object _sync = new();
    readonly HashSet<Task> _clients = [];
    CancellationTokenSource? _stop;
    Task? _accept;
    volatile IPEndPoint? _endpoint;
    long _clientFaults;
    bool _disposed;

    public ModbusTcpServer(IModbusStore store, ModbusTcpServerOptions? options = null)
    {
        _processor = new(store);
        _options = options ?? new();
        ArgumentNullException.ThrowIfNull(_options.Clock);
        ArgumentNullException.ThrowIfNull(_options.Address);
        if (_options.Port is < 0 or > 65535 || _options.MaxClients is < 1 or > 1024)
            throw new ArgumentOutOfRangeException(nameof(options));
        foreach (var timeout in new[] { _options.IdleTimeout, _options.FrameTimeout })
            if (timeout < TimeSpan.FromMilliseconds(1) || timeout > TimeSpan.FromHours(1))
                throw new ArgumentOutOfRangeException(nameof(options));
    }

    public IPEndPoint? LocalEndpoint => _endpoint is { } endpoint ? new(endpoint.Address, endpoint.Port) : null;
    public int ClientCount { get { lock (_sync) return _clients.Count; } }
    public long ClientFaults => Interlocked.Read(ref _clientFaults);
    public Task Completion => _accept ?? Task.CompletedTask;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_stop != null) return;
            var listener = new TcpListener(_options.Address, _options.Port);
            try
            {
                listener.Start(_options.MaxClients);
                _stop = new();
                _endpoint = (IPEndPoint)listener.LocalEndpoint;
                _accept = AcceptLoopAsync(listener, _stop.Token);
            }
            catch { listener.Stop(); throw; }
        }
        finally { _lifecycle.Release(); }
    }

    async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
                catch (SocketException ex) when (ex.SocketErrorCode is SocketError.ConnectionReset or SocketError.ConnectionAborted)
                { continue; }
                if (ClientCount >= _options.MaxClients || ct.IsCancellationRequested)
                {
                    client.Dispose();
                    continue;
                }
                Task task = ServeAsync(client, ct);
                lock (_sync) _clients.Add(task);
                _ = RemoveAsync(task);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (SocketException ex) when (ct.IsCancellationRequested && ex.SocketErrorCode == SocketError.OperationAborted) { }
        finally
        {
            listener.Stop();
            _endpoint = null;
        }
    }

    async Task RemoveAsync(Task task)
    {
        try { await task.ConfigureAwait(false); }
        finally { lock (_sync) _clients.Remove(task); }
    }

    async Task ServeAsync(TcpClient connection, CancellationToken stop)
    {
        using (connection)
        try
        {
            connection.NoDelay = true;
            var stream = connection.GetStream();
            var header = new byte[7];
            while (!stop.IsCancellationRequested)
            {
                using (var timer = new CancellationTokenSource(_options.IdleTimeout, _options.Clock))
                using (var idle = CancellationTokenSource.CreateLinkedTokenSource(stop, timer.Token))
                {
                    if (await stream.ReadAsync(header.AsMemory(0, 1), idle.Token).ConfigureAwait(false) == 0) return;
                }
                using var deadline = new CancellationTokenSource(_options.FrameTimeout, _options.Clock);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, deadline.Token);
                var ct = linked.Token;
                await stream.ReadExactlyAsync(header.AsMemory(1), ct).ConfigureAwait(false);
                int length = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4));
                if (header[2] != 0 || header[3] != 0 || length is < 2 or > 254) return;
                byte[] pdu = new byte[length - 1];
                await stream.ReadExactlyAsync(pdu, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                // One emulated station. Silently ignore other units after consuming the entire ADU.
                if (header[6] != _options.UnitId) continue;
                var response = _processor.Process(pdu);
                BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(4), (ushort)(response.Length + 1));
                byte[] frame = [.. header, .. response];
                await stream.WriteAsync(frame, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!stop.IsCancellationRequested) Interlocked.Increment(ref _clientFaults);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken = default) => CloseAsync(false, cancellationToken);
    public ValueTask DisposeAsync() => new(CloseAsync(true, default));

    async Task CloseAsync(bool dispose, CancellationToken ct)
    {
        await _lifecycle.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _disposed |= dispose;
            if (_stop == null) return;
            try
            {
                await _stop.CancelAsync().ConfigureAwait(false);
                await _accept!.ConfigureAwait(false);
            }
            finally
            {
                Task[] tasks;
                lock (_sync) tasks = [.. _clients];
                try { await Task.WhenAll(tasks).ConfigureAwait(false); }
                finally
                {
                    lock (_sync) _clients.Clear();
                    _stop.Dispose();
                    _stop = null;
                    _accept = null;
                }
            }
        }
        finally { _lifecycle.Release(); }
    }
}
