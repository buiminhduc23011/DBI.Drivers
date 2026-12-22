using System.Collections.Concurrent;
using System.Threading.Channels;
using DBI.Drivers.Core;
using Opc.Ua;
using Opc.Ua.Client;

namespace DBI.Drivers.OpcUa;

public sealed record OpcUaMonitorOptions(int PublishingIntervalMs = 500, int SamplingIntervalMs = 250,
    uint QueueSize = 16, double? AbsoluteDeadband = null)
{
    internal void Validate()
    {
        if (PublishingIntervalMs is < 10 or > 60000 || SamplingIntervalMs is < 1 or > 60000 ||
            QueueSize is < 1 or > 4096 || AbsoluteDeadband is double d && (!double.IsFinite(d) || d < 0))
            throw new ArgumentException("Invalid sampling, publishing, queue size or deadband.");
    }
}

public sealed record OpcUaChange(OpcUaValue? Value, bool Gap, DateTimeOffset ReceivedUtc);

public sealed class OpcUaWatch : IAsyncDisposable
{
    readonly OpcUaClient _owner;
    readonly Channel<OpcUaChange> _events;
    readonly object _sync = new();
    MonitoredItem? _item;
    int _lost;
    bool _gap;

    internal OpcUaWatch(OpcUaClient owner, OpcUaNode node, OpcUaMonitorOptions options)
    {
        (_owner, Node, Options) = (owner, node, options);
        _events = Channel.CreateBounded<OpcUaChange>(new BoundedChannelOptions((int)options.QueueSize)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            AllowSynchronousContinuations = false
        }, _ => Interlocked.Increment(ref _lost));
    }

    public OpcUaNode Node { get; }
    public OpcUaMonitorOptions Options { get; }
    public ChannelReader<OpcUaChange> Events => _events.Reader;
    public int DroppedEvents => Volatile.Read(ref _lost);
    internal Subscription? Subscription { get; private set; }

    internal void Attach(Subscription subscription, MonitoredItem item)
    {
        lock (_sync)
        {
            Subscription = subscription;
            _item = item;
            item.Notification += OnNotification;
        }
    }

    void OnNotification(MonitoredItem item, MonitoredItemNotificationEventArgs args)
    {
        lock (_sync)
        {
            if (!ReferenceEquals(_item, item)) return;
            foreach (var data in item.DequeueValues())
            {
                var now = _owner.Clock.GetUtcNow();
                _events.Writer.TryWrite(new(OpcUaValue.From(Node.Id, data, now), _gap || data.StatusCode.Overflow, now));
                _gap = false;
            }
        }
    }

    internal void SignalGap(bool detach)
    {
        lock (_sync)
        {
            if (detach)
            {
                if (_item != null) _item.Notification -= OnNotification;
                _item = null;
                Subscription = null;
            }
            if (!_gap) _events.Writer.TryWrite(new(null, true, _owner.Clock.GetUtcNow()));
            _gap = true;
        }
    }

    internal void Complete()
    {
        lock (_sync)
        {
            if (_item != null) _item.Notification -= OnNotification;
            _item = null;
            Subscription = null;
            _events.Writer.TryComplete();
        }
    }

    public ValueTask DisposeAsync() => new(_owner.RemoveWatchAsync(this));
}

public sealed partial class OpcUaClient
{
    readonly ConcurrentDictionary<string, OpcUaWatch> _watches = new(StringComparer.Ordinal);
    internal TimeProvider Clock => _options.Clock;
    public int WatchCount => _watches.Count;

    public Task<OpcUaWatch> SubscribeAsync(OpcUaNode node, OpcUaMonitorOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(node);
        options ??= new();
        options.Validate();
        return RunAsync(async ct =>
        {
            if (_watches.Count >= _options.MaxWatches) throw PlcException.Capacity("OPC UA monitor limit reached.");
            var watch = new OpcUaWatch(this, node, options);
            if (!_watches.TryAdd(node.Id, watch)) throw new ArgumentException("Duplicate monitor ID.");
            try
            {
                await BindAsync(watch, ct).ConfigureAwait(false);
                return watch;
            }
            catch
            {
                _watches.TryRemove(node.Id, out _);
                var sub = watch.Subscription;
                watch.Complete();
                if (sub != null) await DeleteSubscriptionAsync(sub).ConfigureAwait(false);
                throw;
            }
        }, cancellationToken);
    }

    async Task BindAsync(OpcUaWatch watch, CancellationToken ct)
    {
        var session = Current;
        var id = watch.Node.Resolve(session.NamespaceUris);
        var options = watch.Options;
        var sub = new Subscription(session.DefaultSubscription)
        {
            PublishingInterval = options.PublishingIntervalMs,
            PublishingEnabled = true,
            KeepAliveCount = 10,
            LifetimeCount = 60
        };
        var item = new MonitoredItem(sub.DefaultItem)
        {
            StartNodeId = id,
            AttributeId = Attributes.Value,
            SamplingInterval = options.SamplingIntervalMs,
            QueueSize = options.QueueSize,
            DiscardOldest = true,
            MonitoringMode = MonitoringMode.Reporting
        };
        if (options.AbsoluteDeadband.HasValue)
            item.Filter = new DataChangeFilter
            {
                Trigger = DataChangeTrigger.StatusValue,
                DeadbandType = (uint)DeadbandType.Absolute,
                DeadbandValue = options.AbsoluteDeadband.Value
            };
        watch.Attach(sub, item);
        sub.AddItem(item);
        if (!session.AddSubscription(sub)) throw new ServiceResultException(StatusCodes.BadSubscriptionIdInvalid);
        await sub.CreateAsync(ct).ConfigureAwait(false);
        if (!item.Status.Created || ServiceResult.IsBad(item.Status.Error))
            throw new ServiceResultException(item.Status.Error ?? new ServiceResult(StatusCodes.BadMonitoredItemIdInvalid));
    }

    void OnKeepAlive(ISession sender, KeepAliveEventArgs e)
    {
        if (sender == _session && ServiceResult.IsBad(e.Status))
            foreach (var watch in _watches.Values) watch.SignalGap(false);
    }

    async Task RestoreWatchesAsync(CancellationToken ct)
    {
        foreach (var watch in _watches.Values) await BindAsync(watch, ct).ConfigureAwait(false);
    }

    void InvalidateWatches()
    {
        foreach (var watch in _watches.Values) watch.SignalGap(true);
    }

    void CompleteWatches()
    {
        foreach (var watch in _watches.Values) watch.Complete();
        _watches.Clear();
    }

    internal async Task RemoveWatchAsync(OpcUaWatch watch)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_watches.TryGetValue(watch.Node.Id, out var current) || !ReferenceEquals(watch, current)) return;
            _watches.TryRemove(watch.Node.Id, out _);
            var sub = watch.Subscription;
            watch.Complete();
            if (sub != null) await DeleteSubscriptionAsync(sub).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    async Task DeleteSubscriptionAsync(Subscription sub)
    {
        using var cleanup = new CancellationTokenSource(_options.OperationTimeout, Clock);
        try
        {
            if (_session != null) await _session.RemoveSubscriptionAsync(sub, cleanup.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is ServiceResultException or OperationCanceledException or IOException)
        { await CloseSessionAsync().ConfigureAwait(false); }
        finally { sub.Dispose(); }
    }
}
