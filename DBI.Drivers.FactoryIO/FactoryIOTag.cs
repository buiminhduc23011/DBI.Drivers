using DBI.Drivers.Core;

namespace DBI.Drivers.FactoryIO;

public enum FactoryIOKind { Input, Output }

/// <summary>Metadata and values observed at discovery time. Use the stable id for addressing, names can repeat.</summary>
public sealed record FactoryIOTag(string Id, string Name, int Address, PlcDataType DataType, FactoryIOKind Kind,
    object Value, bool OpenCircuit, bool ShortCircuit, bool IsForced, object ForcedValue)
{
    public PlcTagRequest Request(string? localId = null) => new(localId ?? Id, Id, DataType);
}

public sealed record FactoryIOWrite(PlcTagRequest Tag, object Value);

public sealed record FactoryIOOptions
{
    public PlcConnectionOptions Connection { get; init; } = new("127.0.0.1", 7410);
    public bool UseHttps { get; init; }
    public int MaxTags { get; init; } = 4096;
    public int MaxBodyBytes { get; init; } = 2 * 1024 * 1024;
    public TimeProvider Clock { get; init; } = TimeProvider.System;
    /// <summary>Optional factory for test transports. Each call must return a new handler owned by the client.</summary>
    public Func<HttpMessageHandler>? HandlerFactory { get; init; }

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(Connection);
        ArgumentNullException.ThrowIfNull(Clock);
        Connection.Validate();
        if (MaxTags is < 1 or > 16384 || MaxBodyBytes is < 256 or > 16777216)
            throw new ArgumentOutOfRangeException(nameof(MaxTags));
    }
}
