using DBI.Drivers.Core;
using Opc.Ua;
using Opc.Ua.Client;

namespace DBI.Drivers.OpcUa;

public sealed partial class OpcUaClient
{
    public async Task<PlcReadResult<T>> ReadAsync<T>(OpcUaNode node, CancellationToken cancellationToken = default)
    {
        var value = (await ReadManyAsync([node], cancellationToken).ConfigureAwait(false))[0];
        if (value.Quality == PlcQuality.Good && value.Value is T typed)
            return new(node.Id, typed, PlcQuality.Good, null, value.TimestampUtc, value.TimestampSource);
        return new(node.Id, default, value.Quality == PlcQuality.Uncertain ? PlcQuality.Uncertain : PlcQuality.Bad,
            value.Quality == PlcQuality.Good ? new(PlcErrorKind.Conversion, "Unexpected OPC UA data type.") :
                new(PlcErrorKind.Device, value.Status.ToString(), value.Status.Code), value.TimestampUtc, value.TimestampSource);
    }

    public Task<IReadOnlyList<OpcUaValue>> ReadManyAsync(IReadOnlyList<OpcUaNode> nodes, CancellationToken cancellationToken = default)
    {
        var input = Snapshot(nodes);
        return RunAsync<IReadOnlyList<OpcUaValue>>(async ct =>
        {
            var session = Current;
            var request = new ReadValueIdCollection();
            var indices = new List<int>();
            var results = new OpcUaValue[input.Length];
            for (int i = 0; i < input.Length; i++)
            {
                try
                {
                    var node = input[i].Resolve(session.NamespaceUris);
                    request.Add(new ReadValueId { NodeId = node, AttributeId = Attributes.Value });
                    indices.Add(i);
                }
                catch (ServiceResultException error)
                { results[i] = new(input[i].Id, null, error.StatusCode, null, null, Now); }
            }
            if (request.Count == 0) return results;
            var response = await session.ReadAsync(null, 0, TimestampsToReturn.Both, request, ct).ConfigureAwait(false);
            if (response.Results.Count != indices.Count) throw PlcException.Frame("OPC UA read result count mismatch.");
            for (int i = 0; i < indices.Count; i++)
            {
                int index = indices[i];
                results[index] = OpcUaValue.From(input[index].Id, response.Results[i], Now);
            }
            return results;
        }, cancellationToken, retryRead: true);
    }

    public async Task<PlcWriteResult> WriteAsync<T>(OpcUaNode node, T value, CancellationToken cancellationToken = default)
        => (await WriteManyAsync([new(node, value!)], cancellationToken).ConfigureAwait(false))[0];

    public async Task<IReadOnlyList<PlcWriteResult>> WriteManyAsync(IReadOnlyList<OpcUaWrite> writes,
        CancellationToken cancellationToken = default)
    {
        var input = Snapshot(writes);
        var results = new PlcWriteResult[input.Length];
        bool dispatched = false;
        try
        {
            return await RunAsync<IReadOnlyList<PlcWriteResult>>(async ct =>
            {
                var session = Current;
                var request = new WriteValueCollection();
                var indices = new List<int>();
                for (int i = 0; i < input.Length; i++)
                {
                    var item = input[i];
                    try
                    {
                        var node = item.Node.Resolve(session.NamespaceUris);
                        if (!IsSupported(item.Value)) throw new ServiceResultException(StatusCodes.BadTypeMismatch);
                        request.Add(new WriteValue
                        {
                            NodeId = node,
                            AttributeId = Attributes.Value,
                            Value = new DataValue(new Variant(item.Value))
                        });
                        indices.Add(i);
                    }
                    catch (ServiceResultException error)
                    {
                        results[i] = new(item.Node.Id, PlcWriteOutcome.NotSent, new(
                            error.StatusCode == StatusCodes.BadTypeMismatch ? PlcErrorKind.Conversion : PlcErrorKind.Address,
                            "Invalid local node or value.", error.StatusCode), Now);
                    }
                }
                if (request.Count == 0) return results;
                // The SDK can transparently split an oversized Write. Reject before the first service call.
                if (session.OperationLimits?.MaxNodesPerWrite is > 0 and var max && request.Count > max)
                    throw PlcException.Capacity("Write exceeds the server MaxNodesPerWrite limit.");
                ct.ThrowIfCancellationRequested();
                dispatched = true;
                var response = await session.WriteAsync(null, request, ct).ConfigureAwait(false);
                if (response.Results.Count != indices.Count) throw PlcException.Frame("OPC UA write result count mismatch.");
                for (int i = 0; i < indices.Count; i++)
                {
                    int index = indices[i];
                    var status = response.Results[i];
                    bool good = status.Code == StatusCodes.Good;
                    var outcome = good ? PlcWriteOutcome.Confirmed :
                        StatusCode.IsBad(status) ? PlcWriteOutcome.Rejected : PlcWriteOutcome.Unknown;
                    results[index] = new(input[index].Node.Id, outcome,
                        good ? null : new(PlcErrorKind.Device, status.ToString(), status.Code), Now);
                }
                return results;
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or ServiceResultException
            or IOException or ObjectDisposedException or PlcException)
        {
            var error = ex switch
            {
                PlcException p => p.Error,
                OperationCanceledException => new PlcError(PlcErrorKind.Cancelled, "OPC UA write cancelled.",
                    (ex.InnerException as ServiceResultException)?.StatusCode),
                TimeoutException => new PlcError(PlcErrorKind.Timeout, "OPC UA write timed out.",
                    (ex.InnerException as ServiceResultException)?.StatusCode),
                ServiceResultException e => new PlcError(PlcErrorKind.Transport, "OPC UA service failure.", e.StatusCode),
                ObjectDisposedException => new PlcError(PlcErrorKind.Disposed, "Client disposed."),
                _ => new PlcError(PlcErrorKind.Transport, "OPC UA transport failed.")
            };
            for (int i = 0; i < results.Length; i++)
                results[i] ??= new(input[i].Node.Id, dispatched ? PlcWriteOutcome.Unknown : PlcWriteOutcome.NotSent, error, Now);
            return results;
        }
    }

    static bool IsSupported(object? value) => value switch
    {
        bool or byte or sbyte or short or ushort or int or uint or long or ulong or DateTime or Guid => true,
        float f => float.IsFinite(f),
        double d => double.IsFinite(d),
        string s => s.Length <= 65536,
        byte[] b => b.Length <= 1024 * 1024,
        Array a when a.Rank == 1 && a.Length <= 65536 && a.GetType().GetElementType()!.IsPrimitive
            => a.Cast<object>().All(IsSupported),
        _ => false
    };

    T[] Snapshot<T>(IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count > _options.MaxNodes) throw PlcException.Capacity("Too many nodes for a single service call.");
        var copy = items.ToArray();
        if (copy.Any(x => x == null || x is OpcUaWrite { Node: null })) throw new ArgumentException("Null OPC UA node.");
        return copy;
    }

    public Task<IReadOnlyList<OpcUaBrowseItem>> BrowseAsync(OpcUaNode root, uint pageSize = 100, int maxResults = 1000,
        CancellationToken cancellationToken = default)
    {
        if (pageSize is 0 or > 4096 || maxResults is < 1 or > 65536) throw new ArgumentOutOfRangeException(nameof(pageSize));
        return RunAsync<IReadOnlyList<OpcUaBrowseItem>>(async ct =>
        {
            var session = Current;
            var request = new BrowseDescription
            {
                NodeId = root.Resolve(session.NamespaceUris),
                BrowseDirection = BrowseDirection.Forward,
                ReferenceTypeId = ReferenceTypeIds.HierarchicalReferences,
                IncludeSubtypes = true,
                ResultMask = (uint)BrowseResultMask.All
            };
            byte[]? point = null;
            var entries = new List<OpcUaBrowseItem>();
            try
            {
                var page = (await session.BrowseAsync(null, null, pageSize, [request], ct).ConfigureAwait(false)).Results;
                for (int pages = 1; ; pages++)
                {
                    if (page.Count != 1) throw PlcException.Frame("Unexpected browse result count.");
                    var result = page[0];
                    point = result.ContinuationPoint;
                    if (StatusCode.IsBad(result.StatusCode)) throw new ServiceResultException(result.StatusCode);
                    foreach (var reference in result.References)
                    {
                        var node = reference.NodeId;
                        string? uri = node.NamespaceUri ?? session.NamespaceUris.GetString(node.NamespaceIndex);
                        // Keep local browse results reusable after a namespace table change.
                        bool portable = node.ServerIndex == 0 && !string.IsNullOrEmpty(uri);
                        entries.Add(new(portable ? new NodeId(node.Identifier, 0).ToString() : node.ToString(),
                            portable ? uri : null, reference.BrowseName.Name, reference.NodeClass));
                        if (entries.Count == maxResults) return entries;
                    }
                    if (point is not { Length: > 0 }) return entries;
                    if (pages == 256) throw PlcException.Capacity("Too many browse pages.");
                    page = (await session.BrowseNextAsync(null, false, [point], ct).ConfigureAwait(false)).Results;
                }
            }
            finally
            {
                if (point is { Length: > 0 })
                {
                    using var cleanup = new CancellationTokenSource(_options.OperationTimeout, _options.Clock);
                    try { await session.BrowseNextAsync(null, true, [point], cleanup.Token).ConfigureAwait(false); }
                    catch (Exception e) when (e is ServiceResultException or OperationCanceledException or IOException)
                    {
                        // Closing a session also releases any server-side continuation points that could not be returned.
                        await CloseSessionAsync().ConfigureAwait(false);
                    }
                }
            }
        }, cancellationToken);
    }
}
