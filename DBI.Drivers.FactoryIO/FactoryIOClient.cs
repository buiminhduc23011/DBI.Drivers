using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DBI.Drivers.Core;

namespace DBI.Drivers.FactoryIO;

/// <summary>Factory I/O Web API. Explicit Connect fetches the scene catalog. No forced writes or automatic polling.</summary>
public sealed partial class FactoryIOClient : IPlcClient
{
    readonly FactoryIOOptions _options;
    readonly SemaphoreSlim _gate = new(1);
    readonly SemaphoreSlim _lifecycle = new(1);
    readonly object _sync = new();
    CancellationTokenSource _stop = new();
    volatile PlcConnectionState _state;
    bool _closing;
    int _pending;
    HttpClient? _client;
    Dictionary<string, FactoryIOTag> _catalog = new(StringComparer.Ordinal);
    DateTimeOffset Now => _options.Clock.GetUtcNow();

    public FactoryIOClient(FactoryIOOptions? options = null)
    {
        _options = options ?? new();
        _options.Validate();
    }

    public PlcConnectionState State => _state;
    public DriverCapabilities Capabilities => DriverCapabilities.Read | DriverCapabilities.BatchRead |
        DriverCapabilities.Write | DriverCapabilities.BatchWrite;

    /// <summary>Snapshot as of ConnectAsync or RefreshTagsAsync. Names need not be unique.</summary>
    public IReadOnlyList<FactoryIOTag> Tags => Volatile.Read(ref _catalog).Values.ToArray();

    public Task ConnectAsync(CancellationToken cancellationToken = default) => DiscoverAsync(false, cancellationToken);
    public Task RefreshTagsAsync(CancellationToken cancellationToken = default) => DiscoverAsync(true, cancellationToken);

    Task DiscoverAsync(bool refresh, CancellationToken cancellationToken) => RunAsync(async ct =>
    {
        if (!refresh && _state == PlcConnectionState.Communicating) return true;
        _client ??= CreateClient();
        try
        {
            var catalog = await RequestAsync<Dictionary<string, FactoryIOTag>>("api/tags", null, false,
                json => FactoryIOJson.Catalog(json, _options.MaxTags), ct).ConfigureAwait(false);
            Volatile.Write(ref _catalog, catalog);
            _state = PlcConnectionState.Communicating;
            return true;
        }
        catch
        {
            Drop();
            throw;
        }
    }, _options.Connection.ConnectTimeout, cancellationToken);

    HttpClient CreateClient()
    {
        var connection = _options.Connection;
        var handler = _options.HandlerFactory?.Invoke() ?? new SocketsHttpHandler
        {
            UseProxy = false, UseCookies = false, AllowAutoRedirect = false,
            ConnectTimeout = connection.ConnectTimeout, MaxResponseHeadersLength = 32,
            // Factory I/O documents HTTP/1.0. Avoid replay on stale pooled connections.
            PooledConnectionLifetime = TimeSpan.Zero
        };
        return new HttpClient(handler)
        {
            BaseAddress = new UriBuilder(_options.UseHttps ? "https" : "http", connection.Host, connection.Port).Uri,
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, TimeSpan timeout, CancellationToken ct)
    {
        using var timer = new CancellationTokenSource(timeout, _options.Clock);
        CancellationTokenSource linked;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_state == PlcConnectionState.Disposed, this);
            if (_closing) throw new PlcException(new(PlcErrorKind.Disconnected, "Factory I/O is closing."));
            if (_pending >= _options.Connection.MaxPending) throw PlcException.Capacity("Factory I/O queue is full.");
            linked = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, ct, timer.Token);
            _pending++;
        }
        try
        {
            await _gate.WaitAsync(linked.Token).ConfigureAwait(false);
            try { return await operation(linked.Token).ConfigureAwait(false); }
            finally { _gate.Release(); }
        }
        catch (OperationCanceledException ex) when (timer.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new PlcException(new(PlcErrorKind.Timeout, "Factory I/O deadline expired."), innerException: ex);
        }
        finally
        {
            linked.Dispose();
            lock (_sync) _pending--;
        }
    }

    async Task<T> RequestAsync<T>(string path, byte[]? body, bool write, Func<JsonElement, T> parse,
        CancellationToken ct, Action? dispatch = null)
    {
        if (_client == null) throw new PlcException(new(PlcErrorKind.Disconnected, "Connect first."));
        if (body?.Length > _options.MaxBodyBytes) throw PlcException.Capacity("Factory I/O request too large.");
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(write ? HttpMethod.Put : HttpMethod.Get, path);
                if (body != null)
                {
                    request.Content = new ByteArrayContent(body);
                    request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                }
                ct.ThrowIfCancellationRequested();
                dispatch?.Invoke();
                using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (response.StatusCode != HttpStatusCode.OK)
                    throw PlcException.Device((uint)response.StatusCode, "Factory I/O HTTP request failed.");
                if (response.Content.Headers.ContentLength > _options.MaxBodyBytes)
                    throw PlcException.Frame("Factory I/O response too large.");
                await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var buffer = new MemoryStream();
                var bytes = new byte[8192];
                while (true)
                {
                    int n = await input.ReadAsync(bytes, ct).ConfigureAwait(false);
                    if (n == 0) break;
                    if (buffer.Length + n > _options.MaxBodyBytes) throw PlcException.Frame("Factory I/O response too large.");
                    buffer.Write(bytes, 0, n);
                }
                using var doc = JsonDocument.Parse(buffer.GetBuffer().AsMemory(0, (int)buffer.Length),
                    new JsonDocumentOptions { MaxDepth = 8 });
                var result = parse(doc.RootElement);
                ct.ThrowIfCancellationRequested();
                return result;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
            {
                ct.ThrowIfCancellationRequested();
                if (write || attempt >= _options.Connection.ReadRetries)
                {
                    Drop();
                    throw new PlcException(new(ex is OperationCanceledException ? PlcErrorKind.Timeout : PlcErrorKind.Transport,
                        "Factory I/O HTTP transport failed."), write, ex);
                }
                await Task.Delay(_options.Connection.RetryDelay * (attempt + 1), _options.Clock, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or OverflowException)
            { throw PlcException.Frame("Malformed Factory I/O JSON."); }
        }
    }

    void Drop()
    {
        _state = PlcConnectionState.Disconnected;
        _client?.Dispose();
        _client = null;
        Volatile.Write(ref _catalog, new(StringComparer.Ordinal));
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
                if (_state == PlcConnectionState.Disposed) return;
                _closing = true;
            }
            await _stop.CancelAsync().ConfigureAwait(false);
            await _gate.WaitAsync().ConfigureAwait(false);
            try { Drop(); }
            finally
            {
                lock (_sync)
                {
                    _stop.Dispose();
                    if (dispose) _state = PlcConnectionState.Disposed;
                    else _stop = new();
                    _closing = false;
                }
                _gate.Release();
            }
        }
        finally { _lifecycle.Release(); }
    }
}
