using System.Text.Json;
using DBI.Drivers.Core;

namespace DBI.Drivers.FactoryIO;

public sealed partial class FactoryIOClient
{
    PlcError? Check(PlcTagRequest tag, bool write)
    {
        if (string.IsNullOrWhiteSpace(tag.Id) || string.IsNullOrWhiteSpace(tag.Address) || tag.Address.Length > 256)
            return new(PlcErrorKind.Address, "Expected a local ID and a Factory I/O tag ID.");
        if (tag.Count != 1 || tag.ByteOrder != ByteOrder.Device || tag.WordOrder != WordOrder.Device || tag.Text != null)
            return new(PlcErrorKind.Unsupported, "Factory I/O tags are scalar JSON values.");
        if (_state != PlcConnectionState.Communicating)
            return new(PlcErrorKind.Disconnected, "Connect first.");
        if (!_catalog.TryGetValue(tag.Address, out var remote))
            return new(PlcErrorKind.Address, "Tag ID missing from scene. Refresh the catalog if the scene changed.");
        if (remote.DataType != tag.DataType) return new(PlcErrorKind.Conversion, "Factory I/O type mismatch.");
        if (write && remote.Kind != FactoryIOKind.Output) return new(PlcErrorKind.Address, "Inputs are read-only.");
        return null;
    }

    static PlcError Classify(Exception ex) => ex switch
    {
        PlcException error => error.Error,
        OperationCanceledException => new(PlcErrorKind.Cancelled, "Factory I/O operation cancelled."),
        ObjectDisposedException => new(PlcErrorKind.Disposed, "Factory I/O client disposed."),
        _ => new(PlcErrorKind.Transport, "Factory I/O operation failed.")
    };

    public async Task<PlcReadResult<T>> ReadAsync<T>(PlcTagRequest tag, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tag);
        if (typeof(T) != typeof(object) && FactoryIOJson.ClrType(tag.DataType) != typeof(T))
            return new(tag.Id, default, PlcQuality.Bad, new(PlcErrorKind.Conversion, "Requested type mismatch."), Now);
        var read = (await ReadManyAsync([tag], cancellationToken).ConfigureAwait(false)).Results[0];
        return new(read.Id, read.IsGood ? (T)read.Value! : default, read.Quality, read.Error, read.TimestampUtc);
    }

    public async Task<BatchReadResult> ReadManyAsync(IReadOnlyList<PlcTagRequest> tags, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tags);
        if (tags.Count > _options.MaxTags) throw PlcException.Capacity("Too many Factory I/O tags.");
        var input = tags.ToArray();
        if (input.Any(item => item == null)) throw new ArgumentException("Null tag.");
        var results = new PlcReadResult<object>[input.Length];
        PlcReadResult<object> Bad(int i, PlcError error) => new(input[i].Id, null, PlcQuality.Bad, error, Now);
        try
        {
            await RunAsync(async ct =>
            {
                var expected = new Dictionary<string, PlcDataType>(StringComparer.Ordinal);
                for (int i = 0; i < input.Length; i++)
                {
                    var tag = input[i];
                    if (Check(tag, false) is PlcError error) results[i] = Bad(i, error);
                    else expected.TryAdd(tag.Address, tag.DataType);
                }
                if (expected.Count == 0) return false;
                byte[] ids = JsonSerializer.SerializeToUtf8Bytes(expected.Keys);
                var values = await RequestAsync("api/tag/values", ids, false,
                    json => FactoryIOJson.Results(json, expected, false), ct).ConfigureAwait(false);
                for (int i = 0; i < input.Length; i++)
                {
                    if (results[i] != null) continue;
                    var tag = input[i];
                    if (!values.TryGetValue(tag.Address, out var result))
                        results[i] = Bad(i, new(PlcErrorKind.Frame, "Missing Factory I/O result."));
                    else if (result.Error != null) results[i] = Bad(i, result.Error);
                    else results[i] = new(tag.Id, result.Value, PlcQuality.Good, null, Now);
                }
                return true;
            }, _options.Connection.TransactionTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is PlcException or OperationCanceledException or ObjectDisposedException)
        {
            var error = Classify(ex);
            for (int i = 0; i < results.Length; i++) results[i] ??= Bad(i, error);
        }
        return new(results);
    }

    public async Task<PlcWriteResult> WriteAsync<T>(PlcTagRequest tag, T value, CancellationToken cancellationToken = default)
        => (await WriteManyAsync([new(tag, value!)], cancellationToken).ConfigureAwait(false))[0];

    public async Task<IReadOnlyList<PlcWriteResult>> WriteManyAsync(IReadOnlyList<FactoryIOWrite> writes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(writes);
        if (writes.Count > _options.MaxTags) throw PlcException.Capacity("Too many Factory I/O writes.");
        var input = writes.ToArray();
        if (input.Any(item => item?.Tag == null)) throw new ArgumentException("Null tag.");
        var results = new PlcWriteResult[input.Length];
        bool dispatched = false;
        try
        {
            await RunAsync(async ct =>
            {
                var expected = new Dictionary<string, PlcDataType>(StringComparer.Ordinal);
                var duplicates = input.GroupBy(x => x.Tag.Address, StringComparer.Ordinal)
                    .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
                var payload = new List<object>();
                for (int i = 0; i < input.Length; i++)
                {
                    var (tag, value) = input[i];
                    var error = Check(tag, true);
                    if (duplicates.Contains(tag.Address)) error = new(PlcErrorKind.Address, "Ambiguous duplicate write.");
                    if (error == null && !FactoryIOJson.CanEncode(tag.DataType, value))
                        error = new(PlcErrorKind.Conversion, "Invalid Factory I/O value.");
                    if (error != null)
                    {
                        results[i] = new(tag.Id, PlcWriteOutcome.NotSent, error, Now);
                        continue;
                    }
                    expected.Add(tag.Address, tag.DataType);
                    payload.Add(new { id = tag.Address, value });
                }
                if (expected.Count == 0) return false;
                var errors = await RequestAsync("api/tag/values", JsonSerializer.SerializeToUtf8Bytes(payload), true,
                    json => FactoryIOJson.Results(json, expected, true), ct, () => dispatched = true).ConfigureAwait(false);
                // PUT returns only the failed IDs. A well-formed empty array acknowledges the entire list.
                for (int i = 0; i < input.Length; i++)
                {
                    if (results[i] != null) continue;
                    var tag = input[i].Tag;
                    results[i] = errors.TryGetValue(tag.Address, out var failed)
                        ? new(tag.Id, PlcWriteOutcome.Rejected, failed.Error, Now)
                        : new(tag.Id, PlcWriteOutcome.Confirmed, null, Now);
                }
                return true;
            }, _options.Connection.TransactionTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is PlcException or OperationCanceledException or ObjectDisposedException)
        {
            var error = Classify(ex);
            var outcome = !dispatched ? PlcWriteOutcome.NotSent :
                error is { Kind: PlcErrorKind.Device, NativeCode: >= 400 and < 500 }
                    ? PlcWriteOutcome.Rejected : PlcWriteOutcome.Unknown;
            for (int i = 0; i < input.Length; i++)
                results[i] ??= new(input[i].Tag.Id, outcome, error, Now);
        }
        return results;
    }
}
