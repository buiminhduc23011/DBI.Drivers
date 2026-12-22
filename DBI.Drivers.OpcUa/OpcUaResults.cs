using DBI.Drivers.Core;
using Opc.Ua;

namespace DBI.Drivers.OpcUa;

/// <summary>Use an unqualified identifier (e.g. "s=Counter") when supplying a namespace URI.</summary>
public sealed record OpcUaNode(string Id, string NodeId, string? NamespaceUri = null)
{
    internal NodeId Resolve(NamespaceTable table)
    {
        if (string.IsNullOrWhiteSpace(Id) || Id.Length > 256 || string.IsNullOrWhiteSpace(NodeId) || NodeId.Length > 2048)
            throw new ServiceResultException(StatusCodes.BadNodeIdInvalid);
        var text = NodeId;
        if (NamespaceUri != null)
        {
            if (text.StartsWith("ns=", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(NamespaceUri))
                throw new ServiceResultException(StatusCodes.BadNodeIdInvalid);
            int index = table.GetIndex(NamespaceUri);
            if (index < 0) throw new ServiceResultException(StatusCodes.BadNodeIdUnknown);
            text = $"ns={index};{text}";
        }
        var identifier = text.AsSpan(text.IndexOf(';') + 1);
        if (!text.StartsWith("ns=", StringComparison.Ordinal)) identifier = text.AsSpan();
        if (identifier.Length < 3 || identifier[1] != '=' || identifier[0] is not ('s' or 'i' or 'g' or 'b'))
            throw new ServiceResultException(StatusCodes.BadNodeIdInvalid);
        try
        {
            var node = global::Opc.Ua.NodeId.Parse(text);
            if (global::Opc.Ua.NodeId.IsNull(node)) throw new ServiceResultException(StatusCodes.BadNodeIdInvalid);
            return node;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or OverflowException or ServiceResultException)
        { throw new ServiceResultException(StatusCodes.BadNodeIdInvalid); }
    }
}

public sealed record OpcUaWrite(OpcUaNode Node, object Value);
public sealed record OpcUaValue(string Id, object? Value, StatusCode Status, DateTimeOffset? SourceTimestamp,
    DateTimeOffset? ServerTimestamp, DateTimeOffset ReceivedUtc)
{
    public PlcQuality Quality => StatusCode.IsGood(Status) ? PlcQuality.Good :
        StatusCode.IsUncertain(Status) ? PlcQuality.Uncertain : PlcQuality.Bad;
    public DateTimeOffset TimestampUtc => SourceTimestamp ?? ServerTimestamp ?? ReceivedUtc;
    public TimestampSource TimestampSource => SourceTimestamp != null ? TimestampSource.Device :
        ServerTimestamp != null ? TimestampSource.Server : TimestampSource.Client;

    internal static OpcUaValue From(string id, DataValue data, DateTimeOffset now)
    {
        var status = data.StatusCode;
        if (data.Value == null && StatusCode.IsGood(status)) status = StatusCodes.BadNoData;
        if (StatusCode.IsGood(status) && (data.Value is double d && !double.IsFinite(d) ||
            data.Value is float f && !float.IsFinite(f) ||
            data.Value is double[] doubles && doubles.Any(x => !double.IsFinite(x)) ||
            data.Value is float[] singles && singles.Any(x => !float.IsFinite(x))))
            status = StatusCodes.BadOutOfRange;
        return new(id, StatusCode.IsBad(status) ? null : data.Value, status,
            Utc(data.SourceTimestamp), Utc(data.ServerTimestamp), now);
    }

    static DateTimeOffset? Utc(DateTime value) => value == DateTime.MinValue ? null : new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}

public sealed record OpcUaBrowseItem(string NodeId, string? NamespaceUri, string Name, NodeClass NodeClass);
