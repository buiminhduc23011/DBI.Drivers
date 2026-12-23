using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;

namespace DBI.Drivers.Fanuc;

/// <summary>Read-only FOCAS2 Ethernet client. No SDK or worker is started at construction.</summary>
public sealed class FocasClient : IPlcClient
{
    readonly FocasConfiguration _config;
    readonly Func<IFocasSdk> _factory;
    readonly TimeProvider _clock;
    readonly SessionGate _gate;
    volatile FocasWorker? _worker;
    volatile PlcError? _cleanupError;
    int _generation;

    public FocasClient(FocasConfiguration configuration, Func<IFocasSdk> sdkFactory, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        configuration.Validate();
        _config = configuration;
        _factory = sdkFactory ?? throw new ArgumentNullException(nameof(sdkFactory));
        _clock = clock ?? TimeProvider.System;
        _gate = new(configuration.MaxPending, _clock);
    }

    /// <summary>Use a trusted absolute path to the caller's licensed Fwlib32.dll or Fwlib64.dll.</summary>
    public static FocasClient FromInstalledSdk(FocasConfiguration configuration, string dllPath, TimeProvider? clock = null)
    {
        string path = FocasNativeSdk.ValidatePath(dllPath);
        return new(configuration, () => new FocasNativeSdk(path), clock);
    }

    public DriverCapabilities Capabilities => DriverCapabilities.Read | DriverCapabilities.BatchRead;
    public PlcConnectionState State => _gate.IsDisposed ? PlcConnectionState.Disposed :
        _worker?.State ?? PlcConnectionState.Disconnected;
    public FocasSystemInfo? SystemInfo => _worker?.Identity;
    public int Generation => Volatile.Read(ref _generation);
    public PlcError? LastCleanupError => _cleanupError;
    /// <summary>Completion of the current worker's eventual native cleanup. Useful after a timed-out close.</summary>
    public Task<PlcError?> Cleanup => _worker?.Stopped ?? Task.FromResult(_cleanupError);

    public Task ConnectAsync(CancellationToken cancellationToken = default) =>
        _gate.RunAsync(OpenAsync, _config.ConnectTimeout, cancellationToken);

    async Task<FocasWorker> OpenAsync(CancellationToken ct)
    {
        if (_worker?.State == PlcConnectionState.Communicating) return _worker;
        if (_worker != null)
        {
            _worker.Stop();
            _cleanupError = await _worker.Stopped.WaitAsync(ct).ConfigureAwait(false);
            _worker = null;
        }
        ct.ThrowIfCancellationRequested();
        var worker = new FocasWorker();
        _worker = worker;
        try
        {
            await worker.OpenAsync(_factory, _config, ct).ConfigureAwait(false);
            Interlocked.Increment(ref _generation);
            return worker;
        }
        catch
        {
            worker.Stop();
            throw;
        }
    }

    public Task DisconnectAsync(CancellationToken cancellationToken = default) =>
        _gate.CloseAsync(false, CloseAsync, cancellationToken);

    public ValueTask DisposeAsync() => new(_gate.CloseAsync(true, CloseAsync));

    async Task CloseAsync()
    {
        if (_worker == null) return;
        _worker.Stop();
        try
        {
            _cleanupError = await _worker.Stopped.WaitAsync(_config.TransactionTimeout, _clock).ConfigureAwait(false);
            _worker = null;
        }
        catch (TimeoutException)
        {
            _cleanupError = new(PlcErrorKind.Timeout, "Native FOCAS call still draining. Observe Cleanup before reuse.");
            throw new PlcException(_cleanupError);
        }
        if (_cleanupError != null) throw new PlcException(_cleanupError);
    }

    public Task<PlcWriteResult> WriteAsync<T>(PlcTagRequest tag, T value, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tag);
        return Task.FromResult(new PlcWriteResult(tag.Id, PlcWriteOutcome.NotSent,
            new(PlcErrorKind.Unsupported, "This FOCAS profile is read-only."), _clock.GetUtcNow()));
    }

    public async Task<PlcReadResult<T>> ReadAsync<T>(PlcTagRequest tag, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tag);
        if (typeof(T) != typeof(object) &&
            !(tag.DataType == PlcDataType.Int16 && typeof(T) == typeof(short)) &&
            !(tag.DataType == PlcDataType.Int32 && typeof(T) == typeof(int)))
            return new(tag.Id, default, PlcQuality.Bad,
                new(PlcErrorKind.Conversion, "Incorrect FOCAS result type."), _clock.GetUtcNow());
        var result = (await ReadManyAsync([tag], cancellationToken).ConfigureAwait(false)).Results[0];
        return new(tag.Id, result.IsGood ? (T)result.Value! : default,
            result.Quality, result.Error, result.TimestampUtc);
    }

    public async Task<BatchReadResult> ReadManyAsync(IReadOnlyList<PlcTagRequest> tags, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tags);
        if (tags.Count > 1024) throw PlcException.Capacity("FOCAS batch is limited to 1024 tags.");
        var input = tags.ToArray();
        var results = new PlcReadResult<object>[input.Length];
        var plan = new Dictionary<FocasFunction, List<(int Index, int Offset)>>();
        PlcReadResult<object> Bad(int i, PlcError error) =>
            new(input[i].Id, null, PlcQuality.Bad, error, _clock.GetUtcNow());

        for (int i = 0; i < input.Length; i++)
        {
            ArgumentNullException.ThrowIfNull(input[i]);
            try
            {
                var (group, offset) = FocasRecord.Resolve(input[i]);
                if (!plan.TryGetValue(group, out var items)) plan[group] = items = [];
                items.Add((i, offset));
            }
            catch (PlcException ex) { results[i] = Bad(i, ex.Error); }
        }
        if (plan.Count == 0) return new(results);

        try
        {
            await _gate.RunAsync(async ct =>
            {
                if (State != PlcConnectionState.Communicating)
                    throw new PlcException(new(PlcErrorKind.Disconnected, "Connect before reading FOCAS data."));
                foreach (var (group, items) in plan)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var bytes = await ReadGroupAsync(group, ct).ConfigureAwait(false);
                        var timestamp = _clock.GetUtcNow();
                        foreach (var (i, offset) in items)
                            results[i] = new(input[i].Id, FocasRecord.Decode(group, bytes, offset),
                                PlcQuality.Good, null, timestamp);
                    }
                    catch (PlcException ex) when (ex.Error.Kind == PlcErrorKind.Device && _worker?.Stopping == false)
                    {
                        foreach (var (i, _) in items) results[i] = Bad(i, ex.Error);
                    }
                }
                return true;
            }, _config.TransactionTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (PlcException ex)
        {
            for (int i = 0; i < input.Length; i++) results[i] ??= Bad(i, ex.Error);
        }
        return new(results);
    }

    async Task<byte[]> ReadGroupAsync(FocasFunction group, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            var worker = await OpenAsync(ct).ConfigureAwait(false);
            try { return await worker.ReadAsync(group, ct).ConfigureAwait(false); }
            catch (PlcException ex)
            {
                if (ex.Error.Kind != PlcErrorKind.Device) worker.Stop();
                if (attempt >= _config.ReadRetries || ex.Error is not FocasError { Status: -16 or -8 or -1 }) throw;
                await Task.Delay(_config.RetryDelay * (attempt + 1), _clock, ct).ConfigureAwait(false);
            }
        }
    }
}
