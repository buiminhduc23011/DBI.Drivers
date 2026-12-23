using System.Security.Authentication;
using System.Threading.Channels;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;
using MQTTnet;
using MQTTnet.Exceptions;
using MQTTnet.Protocol;

namespace DBI.Drivers.Mqtt;

/// <summary>One broker session with exact, immutable topic routes. No replay queue for outgoing messages.</summary>
public sealed partial class MqttTopicClient : IAsyncDisposable
{
    readonly MqttConfiguration _options;
    readonly PlcSessionServices _services;
    readonly SessionGate _gate;
    readonly Dictionary<string, MqttTopic> _byId = new(StringComparer.Ordinal);
    readonly Dictionary<string, MqttTopic> _inbound = new(StringComparer.Ordinal);
    readonly int _subscribeSize;
    readonly Channel<MqttDelivery> _messages;
    readonly object _sync = new();
    readonly HashSet<ushort> _qos2 = [];
    volatile Connection? _current;
    volatile PlcError? _lastError;
    volatile bool _sessionPresent;
    volatile bool _subscribed;
    volatile bool _clearSession;
    int _dropped, _ignored, _duplicates, _generation, _gaps;
    Task? _recovery;
    CancellationTokenSource _lifetime = new();
    bool _closing;
    DateTimeOffset Now => _services.Clock.GetUtcNow();

    sealed class Connection
    {
        public IMqttClient Client = null!;
        public volatile PlcError? PacketError;
        public volatile bool Ready;
        public bool Accepted;
        public ushort PacketId;
        public byte? ConnectRejection;
        public byte? RejectedPubRec;
        public byte? FailedPubComp;
        public Type? Expected;
        public Queue<MqttDelivery> Early { get; } = new();
        public MqttClientConnectResult? Negotiated;
        public int Queued;
    }

    public MqttTopicClient(MqttConfiguration configuration, IReadOnlyList<MqttTopic> topics,
        PlcSessionServices? services = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(topics);
        configuration.Validate();
        _options = configuration;
        _services = services ?? new();
        _gate = new(configuration.MaxPending, _services.Clock);
        if (topics.Count is < 1 or > 256) throw new ArgumentException("Configure 1..256 MQTT routes.", nameof(topics));
        int subscribeSize = 8;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var route in topics)
        {
            ArgumentNullException.ThrowIfNull(route);
            int length = MqttConfiguration.TextSize(route.Name, 1024, "topic");
            if (route.Name.Contains('+') || route.Name.Contains('#') || route.Name.StartsWith("$share/", StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(route.Id) || route.Id.Length > 256 ||
                !Enum.IsDefined(route.Direction) || !Enum.IsDefined(route.Qos) ||
                !_byId.TryAdd(route.Id, route) || !names.Add(route.Name) || length + 10 > configuration.MaxPacketBytes)
                throw new ArgumentException("Invalid, duplicate or oversized MQTT route.", nameof(topics));
            if (route.Direction != MqttDirection.Publish)
            {
                _inbound.Add(route.Name, route);
                subscribeSize += length + 3;
            }
        }
        _subscribeSize = subscribeSize;
        if (_subscribeSize > configuration.MaxPacketBytes)
            throw new ArgumentException("MQTT subscription packet exceeds the configured budget.", nameof(topics));
        _messages = Channel.CreateBounded<MqttDelivery>(new BoundedChannelOptions(configuration.QueueCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            AllowSynchronousContinuations = false
        }, _ => Interlocked.Increment(ref _dropped));
    }

    public PlcConnectionState State => _gate.IsDisposed ? PlcConnectionState.Disposed :
        _current is { Ready: true, Client.IsConnected: true } ? PlcConnectionState.Communicating :
        _current is { Client.IsConnected: true } ? PlcConnectionState.Open : PlcConnectionState.Disconnected;
    public ChannelReader<MqttDelivery> Messages => _messages.Reader;
    public int Dropped => Volatile.Read(ref _dropped);
    public int Ignored => Volatile.Read(ref _ignored);
    public int SuppressedDuplicates => Volatile.Read(ref _duplicates);
    public int Generation => Volatile.Read(ref _generation);
    public int Gaps => Volatile.Read(ref _gaps);
    public bool SessionPresent => _sessionPresent;
    public bool SessionResetPending => _clearSession;
    public PlcError? LastError => _lastError;
    public bool IsRecovering { get { lock (_sync) return _recovery is { IsCompleted: false }; } }

    public Task ConnectAsync(CancellationToken cancellationToken = default) => _gate.RunAsync(async ct =>
    {
        if (State != PlcConnectionState.Communicating) await OpenAsync(ct).ConfigureAwait(false);
        return true;
    }, _options.ConnectTimeout, cancellationToken);

    public Task ReconnectAsync(CancellationToken cancellationToken = default) => _gate.RunAsync(async ct =>
    {
        await DropAsync(true, ct).ConfigureAwait(false);
        await OpenAsync(ct).ConfigureAwait(false);
        return true;
    }, _options.ConnectTimeout, cancellationToken);

    /// <summary>Discard pending broker state for this ID after reconciling an ambiguous exchange.
    /// This also loses queued deliveries and subscriptions in the previous broker session.</summary>
    public Task ResetSessionAsync(CancellationToken cancellationToken = default) => _gate.RunAsync(async ct =>
    {
        if (!_clearSession)
            throw new PlcException(new(PlcErrorKind.Configuration, "No abandoned MQTT exchange to reset."));
        await OpenAsync(ct, reset: true).ConfigureAwait(false);
        return true;
    }, _options.ConnectTimeout, cancellationToken);

    async Task OpenAsync(CancellationToken ct, bool reset = false)
    {
        if (_clearSession && !reset)
            throw new PlcException(new(PlcErrorKind.Configuration,
                "Reconcile the abandoned MQTT exchange before explicitly resetting the session."));
        await DropAsync(false, ct).ConfigureAwait(false);
        if (_clearSession && _options.Version == MqttVersion.V311)
        {
            // MQTT 3.1.1 has only Clean Session. Clear abandoned state in a short separate session,
            // then reconnect with persistence enabled. Both handshakes share the original deadline.
            await StartAsync(ct, resetOnly: true).ConfigureAwait(false);
            await DropAsync(true, ct).ConfigureAwait(false);
        }
        await StartAsync(ct, resetOnly: false).ConfigureAwait(false);
    }

    async Task StartAsync(CancellationToken ct, bool resetOnly)
    {
        ct.ThrowIfCancellationRequested();
        var connection = new Connection();
        var transport = new MqttTransport(_options, error => connection.PacketError = error,
            packet => Receive(connection, packet), packet => Sending(connection, packet));
        var client = new MqttClientFactory().CreateMqttClient(transport);
        connection.Client = client;
        client.DisconnectedAsync += args => LostAsync(connection, args);
        client.ApplicationMessageReceivedAsync += _ =>
        {
            Interlocked.Decrement(ref connection.Queued);
            return Task.CompletedTask;
        };
        lock (_sync) _current = connection;
        try
        {
            bool cleanStart = !_options.PersistentSession || _clearSession;
            var negotiated = await client.ConnectAsync(_options.Build(_services, cleanStart), ct).ConfigureAwait(false);
            if (negotiated.ResultCode != MqttClientConnectResultCode.Success)
                throw PlcException.Device(connection.ConnectRejection ?? (uint)negotiated.ResultCode, "MQTT broker refused CONNECT.");
            if (negotiated.IsSessionPresent && cleanStart)
                throw PlcException.Frame("Unexpected session on clean MQTT connect.");
            _clearSession = false;
            connection.Negotiated = negotiated;
            _sessionPresent = negotiated.IsSessionPresent;
            if (!negotiated.IsSessionPresent) _subscribed = false;
            if (resetOnly) return;
            if (!_subscribed && _inbound.Count > 0)
            {
                if (negotiated.MaximumPacketSize > 0 && _subscribeSize > negotiated.MaximumPacketSize)
                    throw PlcException.Capacity("MQTT subscription exceeds broker maximum.");
                var builder = new MqttClientSubscribeOptionsBuilder();
                // MQTTnet.Server 5.2 orders SUBACK codes by descending QoS. Send filters in that
                // order so both it and brokers preserving the wire order return a matching list.
                foreach (var item in _inbound.Values.OrderByDescending(i => i.Qos))
                    builder.WithTopicFilter(item.Name, (MqttQualityOfServiceLevel)item.Qos);
                var result = await client.SubscribeAsync(builder.Build(), ct).ConfigureAwait(false);
                if (result.Items.Count != _inbound.Count) throw PlcException.Frame("Incomplete MQTT SUBACK.");
                foreach (var item in result.Items)
                {
                    if ((int)item.ResultCode > 2)
                        throw PlcException.Device((uint)item.ResultCode, "MQTT subscription refused.");
                    if (!_inbound.TryGetValue(item.TopicFilter.Topic, out var route) || (int)item.ResultCode != (int)route.Qos)
                        throw PlcException.Device((uint)item.ResultCode,
                            $"MQTT subscription requested {route?.Qos} but received {item.ResultCode}.");
                }
                _subscribed = true;
            }
            ct.ThrowIfCancellationRequested();
            lock (_sync)
            {
                if (!client.IsConnected || connection.PacketError != null)
                    throw new PlcException(connection.PacketError ?? new(PlcErrorKind.Transport, "MQTT connection lost during setup."));
                connection.Ready = true;
                Interlocked.Increment(ref _generation);
                while (connection.Early.TryDequeue(out var delivery)) _messages.Writer.TryWrite(delivery);
                _lastError = null;
            }
        }
        catch (Exception ex)
        {
            var error = connection.PacketError ?? Failure(ex);
            _lastError = error;
            lock (_sync)
            {
                if (_options.PersistentSession && connection.Early.Count > 0) _clearSession = true;
            }
            await DropAsync(false, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            throw new PlcException(error);
        }
    }

    static PlcError Failure(Exception ex)
    {
        if (ex is PlcException p) return p.Error;
        for (Exception? cause = ex; cause != null; cause = cause.InnerException)
        {
            if (cause is MqttProtocolViolationException) return new(PlcErrorKind.Frame, "Malformed MQTT packet.");
            if (cause is MqttCommunicationTimedOutException or TimeoutException)
                return new(PlcErrorKind.Timeout, "MQTT transaction timed out.");
            if (cause is AuthenticationException)
                return new(PlcErrorKind.Configuration, "TLS authentication failed.");
        }
        return new(PlcErrorKind.Transport, "MQTT connection failed.");
    }

    Task LostAsync(Connection connection, MqttClientDisconnectedEventArgs args)
    {
        lock (_sync)
        {
            if (connection != _current || !connection.Ready || _closing) return Task.CompletedTask;
            connection.Ready = false;
            Interlocked.Increment(ref _gaps);
            _lastError = connection.PacketError ?? (args.Exception != null ? Failure(args.Exception) :
                new(PlcErrorKind.Transport, "MQTT peer disconnected.", (uint)args.Reason));
            if (args.Reason != MqttClientDisconnectReason.NotAuthorized &&
                _lastError.Kind is PlcErrorKind.Transport or PlcErrorKind.Timeout)
                StartRecovery();
        }
        return Task.CompletedTask;
    }

    void StartRecovery()
    {
        // Called under _sync. A single bounded loop owns all reconnect attempts.
        if (!_closing && !_clearSession && _options.ReconnectAttempts != 0 && _recovery is not { IsCompleted: false })
            _recovery = RecoverAsync(_lifetime.Token);
    }

    async Task RecoverAsync(CancellationToken ct)
    {
        for (int attempt = 1; attempt <= _options.ReconnectAttempts; attempt++)
        {
            try
            {
                await Task.Delay(_options.ReconnectDelay * attempt, _services.Clock, ct).ConfigureAwait(false);
                await ConnectAsync(ct).ConfigureAwait(false);
                if (State == PlcConnectionState.Communicating) return;
            }
            catch (OperationCanceledException) { return; }
            catch (PlcException e)
            {
                if (ct.IsCancellationRequested || e.Error.Kind is not (PlcErrorKind.Transport or PlcErrorKind.Timeout or PlcErrorKind.Capacity))
                    return;
            }
        }
    }

    public Task DisconnectAsync(CancellationToken cancellationToken = default) => CloseAsync(false, cancellationToken);
    public ValueTask DisposeAsync() => new(CloseAsync(true, default));

    Task CloseAsync(bool dispose, CancellationToken ct) => _gate.CloseAsync(dispose, async () =>
    {
        Task? recovery;
        lock (_sync)
        {
            _closing = true;
            recovery = _recovery;
        }
        await _lifetime.CancelAsync().ConfigureAwait(false);
        if (recovery != null) await recovery.ConfigureAwait(false);
        using var deadline = new CancellationTokenSource(_options.TransactionTimeout, _services.Clock);
        using var cleanup = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, ct);
        await DropAsync(true, cleanup.Token).ConfigureAwait(false);
        lock (_sync)
        {
            _lifetime.Dispose();
            if (dispose)
            {
                _messages.Writer.TryComplete();
                _qos2.Clear();
            }
            else
            {
                _lifetime = new();
                _closing = false;
            }
        }
    }, ct);

    async Task DropAsync(bool graceful, CancellationToken ct)
    {
        Connection? old;
        lock (_sync)
        {
            old = _current;
            if (old == null) return;
            _current = null;
            if (old.Ready) Interlocked.Increment(ref _gaps);
            old.Ready = false;
            if (!_options.PersistentSession)
            {
                _subscribed = false;
                _qos2.Clear();
            }
        }
        try
        {
            if (graceful && old.Client.IsConnected && !ct.IsCancellationRequested)
                await old.Client.DisconnectAsync(new MqttClientDisconnectOptionsBuilder().Build(), ct).ConfigureAwait(false);
        }
        catch (Exception e) { _lastError = Failure(e); }
        finally { old.Client.Dispose(); }
    }
}
