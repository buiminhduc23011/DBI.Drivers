using System.Collections.Concurrent;
using System.Globalization;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using TwinCAT.Ads;
using TwinCAT.Ads.TypeSystem;

namespace DBI.Drivers.Beckhoff;

/// <summary>TwinCAT ADS through a configured loopback router. One explicit connection per instance.</summary>
public sealed partial class BeckhoffClient : IPlcClient
{
    readonly BeckhoffOptions _options;
    readonly SessionGate _gate;
    readonly AmsAddress _target;
    readonly IConfiguration _router;
    readonly Dictionary<string, SymbolHandle> _handles = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<AdsWatch, byte> _watches = new();
    volatile AdsClient? _client;
    volatile bool _stale;
    volatile PlcConnectionState _state;
    int _generation;
    DateTimeOffset Now => _options.Clock.GetUtcNow();

    sealed record SymbolHandle(IAdsSymbol Symbol, uint Handle);

    public BeckhoffClient(BeckhoffOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _options = options;
        _gate = new(options.MaxPending, options.Clock);
        _target = new AmsAddress(AmsNetId.Parse(options.TargetNetId), options.TargetPort);
        _router = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AmsRouter:ChannelProtocol"] = "Ads",
            ["AmsRouter:ChannelPortType"] = "Loopback",
            ["AmsRouter:LoopbackIP"] = "127.0.0.1",
            ["AmsRouter:LoopbackPort"] = options.RouterPort.ToString(CultureInfo.InvariantCulture)
        }).Build();
    }

    public PlcConnectionState State => _gate.IsDisposed ? PlcConnectionState.Disposed :
        _stale || _client is not { IsConnected: true } ? PlcConnectionState.Disconnected : _state;
    public DriverCapabilities Capabilities => DriverCapabilities.Read | DriverCapabilities.Write |
        DriverCapabilities.BatchRead | DriverCapabilities.Subscription;
    public int Generation => Volatile.Read(ref _generation);

    public Task ConnectAsync(CancellationToken cancellationToken = default) => ConnectCoreAsync(false, cancellationToken);
    public Task ReconnectAsync(CancellationToken cancellationToken = default) => ConnectCoreAsync(true, cancellationToken);

    Task ConnectCoreAsync(bool force, CancellationToken ct) => _gate.RunAsync(async token =>
    {
        if (force || State != PlcConnectionState.Communicating)
            await OpenAsync(token).ConfigureAwait(false);
        return true;
    }, _options.ConnectTimeout, ct);

    async Task OpenAsync(CancellationToken ct)
    {
        if (_client != null) await ReleaseAsync(true, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var client = new AdsClient(_router, NullLoggerFactory.Instance)
        {
            Timeout = (int)Math.Ceiling(_options.TransactionTimeout.TotalMilliseconds)
        };
        lock (_events)
        {
            _stale = false;
            _client = client;
        }
        try
        {
            await client.ConnectAsync(_target, ct).ConfigureAwait(false);
            _state = PlcConnectionState.Open;
            Validate((await client.ReadStateAsync(ct).ConfigureAwait(false)).ErrorCode, ct);
            client.AdsNotification += OnSample;
            client.AdsNotificationsInvalidated += Invalidate;
            client.AdsNotificationError += Invalidate;
            client.ConnectionStateChanged += OnConnectionChanged;
            Validate((await client.RegisterSymbolVersionChangedAsync(Invalidate, ct).ConfigureAwait(false)).ErrorCode, ct);
            Interlocked.Increment(ref _generation);
            foreach (var watch in _watches.Keys)
            {
                if (watch.Stopped) continue;
                try { await AttachAsync(client, watch, ct).ConfigureAwait(false); }
                catch (PlcException e) when (IsLocal(e.Error)) { watch.Report(e.Error, Now); }
            }
            ct.ThrowIfCancellationRequested();
            RequireUsable(client);
            _state = PlcConnectionState.Communicating;
        }
        catch (Exception e)
        {
            await ReleaseAsync(false, ct).ConfigureAwait(false);
            throw Normalize(e, ct);
        }
    }

    void OnConnectionChanged(object? sender, TwinCAT.ConnectionStateChangedEventArgs args)
    {
        if (args.NewState is TwinCAT.ConnectionState.Lost or TwinCAT.ConnectionState.Disconnected)
            Invalidate(sender, args);
    }

    void Invalidate(object? sender, EventArgs args)
    {
        lock (_events)
        {
            if (!ReferenceEquals(sender, _client)) return;
            _stale = true;
            foreach (var watch in _watches.Keys) watch.Gap(Now);
        }
    }

    void RequireUsable(AdsClient client)
    {
        if (_stale || !client.IsConnected)
            throw new PlcException(new(PlcErrorKind.Transport, "ADS connection or symbol table changed."));
    }

    static PlcError Error(AdsErrorCode code)
    {
        uint native = unchecked((uint)code);
        var kind = code switch
        {
            AdsErrorCode.ClientSyncTimeOut or AdsErrorCode.SyncTimeOut or AdsErrorCode.RouterFragmentTimeout or
                AdsErrorCode.DeviceTimeOut => PlcErrorKind.Timeout,
            AdsErrorCode.ClientResponseInvalid or AdsErrorCode.InvalidAmsLength => PlcErrorKind.Frame,
            AdsErrorCode.DeviceSymbolVersionInvalid or AdsErrorCode.DeviceClientUnknown => PlcErrorKind.Transport,
            _ when native is >= 0x700 and < 0x740 => PlcErrorKind.Device,
            _ => PlcErrorKind.Transport
        };
        return new(kind, $"ADS {code}.", native);
    }

    static void Validate(AdsErrorCode code, CancellationToken ct)
    {
        if (code == AdsErrorCode.NoError) return;
        ct.ThrowIfCancellationRequested();
        throw new PlcException(Error(code));
    }

    static bool IsLocal(PlcError e) => e.Kind is PlcErrorKind.Device or PlcErrorKind.Address or
        PlcErrorKind.Conversion or PlcErrorKind.Unsupported or PlcErrorKind.Capacity;

    static Exception Normalize(Exception ex, CancellationToken token)
    {
        if (token.IsCancellationRequested) return new OperationCanceledException(token);
        if (ex is PlcException) return ex;
        var error = ex switch
        {
            AdsErrorException sdk => Error(sdk.ErrorCode),
            TimeoutException => new PlcError(PlcErrorKind.Timeout, "ADS timeout."),
            _ => new PlcError(PlcErrorKind.Transport, "ADS router or target unavailable.")
        };
        return new PlcException(error, innerException: ex);
    }

    Task<T> RunAsync<T>(bool retryRead, Func<AdsClient, CancellationToken, Task<T>> operation, CancellationToken ct) =>
        _gate.RunAsync(async token =>
        {
            if (_client is null) throw new PlcException(new(PlcErrorKind.Disconnected, "Connect first."));
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (attempt != 0) await OpenAsync(token).ConfigureAwait(false);
                    var client = _client!;
                    RequireUsable(client);
                    // Reserve part of the overall deadline for recovery if the router stops replying.
                    client.Timeout = (int)Math.Ceiling(_options.TransactionTimeout.TotalMilliseconds /
                        (retryRead ? _options.ReadRetries - attempt + 1 : 1));
                    return await operation(client, token).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    var failure = Normalize(ex, token);
                    if (failure is PlcException p && IsLocal(p.Error)) throw failure;
                    await ReleaseAsync(false, token).ConfigureAwait(false);
                    if (!retryRead || attempt >= _options.ReadRetries ||
                        failure is not PlcException { Error.Kind: PlcErrorKind.Timeout or PlcErrorKind.Transport })
                        throw failure;
                    await Task.Delay(_options.RetryDelay * (attempt + 1), _options.Clock, token).ConfigureAwait(false);
                }
            }
        }, _options.TransactionTimeout, ct);

    async Task<uint> HandleAsync(AdsClient client, AdsTag tag, bool write, CancellationToken ct)
    {
        string path = tag.Tag.Address;
        if (!_handles.TryGetValue(path, out var entry))
        {
            if (_handles.Count >= _options.MaxHandles)
                throw PlcException.Capacity("ADS handle limit reached. Reconnect to clear the cache.");
            var metadata = await client.ReadSymbolAsync(path, ct).ConfigureAwait(false);
            Validate(metadata.ErrorCode, ct);
            var symbol = metadata.Value ?? throw PlcException.Frame("Missing ADS metadata.");
            tag.Check(symbol, write);
            var result = await client.CreateVariableHandleAsync(path, ct).ConfigureAwait(false);
            Validate(result.ErrorCode, ct);
            entry = new(symbol, result.Handle);
            _handles.Add(path, entry);
        }
        else tag.Check(entry.Symbol, write);
        ct.ThrowIfCancellationRequested();
        RequireUsable(client);
        return entry.Handle;
    }

    public Task DisconnectAsync(CancellationToken cancellationToken = default) =>
        _gate.CloseAsync(false, () => ReleaseAsync(true, cancellationToken), cancellationToken);

    public ValueTask DisposeAsync() => new(_gate.CloseAsync(true, async () =>
    {
        await ReleaseAsync(true, default).ConfigureAwait(false);
        foreach (var watch in _watches.Keys) watch.Complete();
        _watches.Clear();
    }));

    async Task ReleaseAsync(bool graceful, CancellationToken ct)
    {
        var old = _client;
        lock (_events) _client = null;
        _state = PlcConnectionState.Disconnected;
        if (old == null) return;
        old.AdsNotification -= OnSample;
        old.AdsNotificationsInvalidated -= Invalidate;
        old.AdsNotificationError -= Invalidate;
        old.ConnectionStateChanged -= OnConnectionChanged;
        using var timeout = new CancellationTokenSource(_options.TransactionTimeout, _options.Clock);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, ct);
        var token = stop.Token;
        try
        {
            foreach (var watch in _watches.Keys)
            {
                watch.Gap(Now);
                if (graceful && !_stale && watch.Handle is uint id && !token.IsCancellationRequested)
                    await old.DeleteDeviceNotificationAsync(id, token).ConfigureAwait(false);
                watch.Handle = null;
            }
            if (graceful && !_stale)
            {
                foreach (var entry in _handles.Values)
                {
                    if (token.IsCancellationRequested) break;
                    await old.DeleteVariableHandleAsync(entry.Handle, token).ConfigureAwait(false);
                }
                if (!token.IsCancellationRequested)
                    await old.UnregisterSymbolVersionChangedAsync(Invalidate, token).ConfigureAwait(false);
            }
            if (graceful && !token.IsCancellationRequested)
                await old.DisconnectAsync(token).ConfigureAwait(false);
        }
        catch (Exception) { /* The session is being discarded, even if a remote resource cannot be released. */ }
        finally
        {
            _handles.Clear();
            foreach (var watch in _watches.Keys)
            {
                watch.Handle = null;
                watch.Gap(Now);
            }
            // The SDK performs synchronous best-effort unregistration even on a broken socket.
            // Limit that work and preserve the original failure and unknown write outcome.
            try
            {
                old.Timeout = 50;
                old.Dispose();
            }
            catch (Exception ex) when (ex is IOException or AdsErrorException or
                System.Net.Sockets.SocketException or ObjectDisposedException or TimeoutException) { }
        }
    }
}
