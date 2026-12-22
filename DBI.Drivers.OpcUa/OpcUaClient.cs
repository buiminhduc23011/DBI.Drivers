using DBI.Drivers.Core;
using Opc.Ua;
using Opc.Ua.Client;

namespace DBI.Drivers.OpcUa;

/// <summary>One session per client. Explicit reconnect resolves URI-based nodes and recreates monitored items.</summary>
public sealed partial class OpcUaClient : IAsyncDisposable
{
    readonly OpcUaOptions _options;
    readonly ITelemetryContext _telemetry = DefaultTelemetry.Create(_ => { });
    readonly SemaphoreSlim _gate = new(1);
    readonly SemaphoreSlim _lifecycle = new(1);
    readonly object _sync = new();
    CancellationTokenSource _stop = new();
    ISession? _session;
    bool _closing;
    volatile bool _disposed;
    int _pending;
    DateTimeOffset Now => _options.Clock.GetUtcNow();

    public OpcUaClient(OpcUaOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _options = options;
    }

    public PlcConnectionState State => _disposed ? PlcConnectionState.Disposed :
        _session is { Connected: true, KeepAliveStopped: false } ? PlcConnectionState.Communicating : PlcConnectionState.Disconnected;
    public DriverCapabilities Capabilities => DriverCapabilities.Read | DriverCapabilities.Write |
        DriverCapabilities.BatchRead | DriverCapabilities.BatchWrite | DriverCapabilities.Browse | DriverCapabilities.Subscription;

    ISession Current => _session is { Connected: true, KeepAliveStopped: false } s
        ? s : throw new ServiceResultException(StatusCodes.BadSessionClosed);

    public Task ConnectAsync(CancellationToken cancellationToken = default) => ConnectCoreAsync(false, cancellationToken);
    public Task ReconnectAsync(CancellationToken cancellationToken = default) => ConnectCoreAsync(true, cancellationToken);

    Task ConnectCoreAsync(bool force, CancellationToken ct)
        => RunAsync(token => OpenSessionAsync(force, token), ct, _options.ConnectTimeout);

    async Task<bool> OpenSessionAsync(bool force, CancellationToken token)
    {
        if (!force && State == PlcConnectionState.Communicating) return true;
        if (_session != null) await CloseSessionAsync().ConfigureAwait(false);

        var configuration = _options.CreateConfiguration(_telemetry);
        await configuration.ValidateAsync(ApplicationType.Client, token).ConfigureAwait(false);
        var endpointConfiguration = EndpointConfiguration.Create(configuration);
        EndpointDescriptionCollection endpoints;
        using (var discovery = await DiscoveryClient.CreateAsync(configuration, _options.Endpoint,
                   endpointConfiguration, ct: token).ConfigureAwait(false))
        {
            endpoints = await discovery.GetEndpointsAsync(null, token).ConfigureAwait(false);
        }

        var endpoint = endpoints.FirstOrDefault(e =>
            e.SecurityMode == _options.SecurityMode && e.SecurityPolicyUri == _options.SecurityPolicyUri &&
            Uri.TryCreate(e.EndpointUrl, UriKind.Absolute, out var uri) && uri == _options.Endpoint &&
            e.UserIdentityTokens.Any(t => t.TokenType == _options.Identity.TokenType));
        if (endpoint == null) throw new ServiceResultException(StatusCodes.BadSecurityPolicyRejected,
            "Requested endpoint, identity and security policy combination is unavailable.");

        var selected = new ConfiguredEndpoint(null, endpoint, endpointConfiguration);
        var factory = new DefaultSessionFactory(_telemetry);
        _session = await factory.CreateAsync(configuration, selected, updateBeforeConnect: false,
            checkDomain: true, configuration.ApplicationName, (uint)_options.SessionTimeout.TotalMilliseconds,
            _options.Identity, null, token).ConfigureAwait(false);
        try
        {
            _session.DeleteSubscriptionsOnClose = true;
            _session.KeepAlive += OnKeepAlive;
            await RestoreWatchesAsync(token).ConfigureAwait(false);
            return true;
        }
        catch
        {
            await CloseSessionAsync().ConfigureAwait(false);
            throw;
        }
    }

    static bool SessionLost(Exception ex) => ex is IOException || ex is ServiceResultException service &&
        service.StatusCode is StatusCodes.BadSessionClosed or StatusCodes.BadSessionIdInvalid or
            StatusCodes.BadSecureChannelClosed or StatusCodes.BadSecureChannelIdInvalid or
            StatusCodes.BadCommunicationError or StatusCodes.BadConnectionClosed or StatusCodes.BadServerNotConnected;

    async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct,
        TimeSpan? timeout = null, bool retryRead = false)
    {
        using var timer = new CancellationTokenSource(timeout ?? _options.OperationTimeout, _options.Clock);
        CancellationTokenSource linked;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_closing) throw new ServiceResultException(StatusCodes.BadSessionClosed);
            if (_pending >= _options.MaxPending) throw PlcException.Capacity("OPC UA queue full.");
            linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timer.Token, _stop.Token);
            _pending++;
        }
        try
        {
            await _gate.WaitAsync(linked.Token).ConfigureAwait(false);
            try
            {
                int retries = retryRead && _session != null ? _options.ReadRetries : 0;
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        if (attempt > 0) await OpenSessionAsync(true, linked.Token).ConfigureAwait(false);
                        return await operation(linked.Token).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (SessionLost(ex))
                    {
                        await CloseSessionAsync().ConfigureAwait(false);
                        if (attempt >= retries) throw;
                        await Task.Delay(_options.RetryDelay * (attempt + 1), _options.Clock, linked.Token).ConfigureAwait(false);
                    }
                }
            }
            finally { _gate.Release(); }
        }
        catch (OperationCanceledException ex) when (timer.IsCancellationRequested && !ct.IsCancellationRequested)
        { throw new TimeoutException("OPC UA deadline expired.", ex); }
        catch (ServiceResultException ex) when (ct.IsCancellationRequested || _stop.IsCancellationRequested)
        { throw new OperationCanceledException("OPC UA operation cancelled.", ex, linked.Token); }
        catch (ServiceResultException ex) when (timer.IsCancellationRequested || ex.StatusCode is StatusCodes.BadTimeout or StatusCodes.BadRequestTimeout)
        { throw new TimeoutException("OPC UA deadline expired.", ex); }
        finally
        {
            linked.Dispose();
            lock (_sync) _pending--;
        }
    }

    async Task CloseSessionAsync()
    {
        var old = _session;
        _session = null;
        if (old == null) return;
        old.KeepAlive -= OnKeepAlive;
        InvalidateWatches();
        using var close = new CancellationTokenSource(_options.OperationTimeout, _options.Clock);
        try { await old.CloseAsync((int)_options.OperationTimeout.TotalMilliseconds, true, close.Token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is OperationCanceledException or ServiceResultException or IOException or ObjectDisposedException)
        { /* Local resources still belong to this client. */ }
        finally { old.Dispose(); }
    }

    public Task DisconnectAsync(CancellationToken cancellationToken = default) => CloseAsync(false, cancellationToken);
    public ValueTask DisposeAsync() => new(CloseAsync(true, default));

    async Task CloseAsync(bool dispose, CancellationToken ct)
    {
        await _lifecycle.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            lock (_sync)
            {
                if (_disposed) return;
                _closing = true;
            }
            await _stop.CancelAsync().ConfigureAwait(false);
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                await CloseSessionAsync().ConfigureAwait(false);
                if (dispose) CompleteWatches();
            }
            finally
            {
                lock (_sync)
                {
                    _stop.Dispose();
                    if (dispose) _disposed = true;
                    else _stop = new();
                    _closing = false;
                }
                _gate.Release();
            }
        }
        finally { _lifecycle.Release(); }
    }
}
