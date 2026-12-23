namespace DBI.Drivers.Core;

public enum PlcDataType { Bool, Int16, UInt16, Int32, UInt32, Int64, UInt64, Float32, Float64, Bytes, String }
public enum ByteOrder { Device, LittleEndian, BigEndian }
public enum WordOrder { Device, LowFirst, HighFirst }
public enum PlcEncoding { Ascii, Utf8 }
public enum PlcQuality { Good, Uncertain, Bad }
public enum TimestampSource { Client, Server, Device }
public enum PlcConnectionState { Disconnected, Open, Communicating, Disposed }
public enum PlcWriteOutcome { NotSent, Confirmed, Rejected, Unknown }
public enum PlcErrorKind
{
    Configuration, Address, Unsupported, Conversion, Disconnected, Transport, Timeout,
    Cancelled, Frame, Device, Capacity, Disposed
}

[Flags]
public enum DriverCapabilities
{
    None = 0, Read = 1, Write = 2, BatchRead = 4, BatchWrite = 8, Browse = 16,
    Subscription = 32, Traffic = 64, RawRequest = 128, RandomRead = 256
}

public sealed record PlcStringOptions(PlcEncoding Encoding = PlcEncoding.Ascii, bool TrimTrailingNulls = true);

/// <summary>Count denotes elements, or the fixed field size in bytes for Bytes and String.</summary>
public sealed record PlcTagRequest(string Id, string Address, PlcDataType DataType, int Count = 1,
    ByteOrder ByteOrder = ByteOrder.Device, WordOrder WordOrder = WordOrder.Device, PlcStringOptions? Text = null);

/// <summary>Protocols may add structured details such as a native error class or response type.</summary>
public record PlcError(PlcErrorKind Kind, string Message, uint? NativeCode = null);

public sealed record PlcReadResult<T>(string Id, T? Value, PlcQuality Quality, PlcError? Error,
    DateTimeOffset TimestampUtc, TimestampSource TimestampSource = TimestampSource.Client)
{
    public bool IsGood => Quality == PlcQuality.Good && Error is null;
    public T GetValueOrThrow() => IsGood ? Value! : throw new PlcException(Error ?? new(PlcErrorKind.Conversion, "Value unavailable."));
}

public sealed record PlcWriteResult(string Id, PlcWriteOutcome Outcome, PlcError? Error,
    DateTimeOffset TimestampUtc, TimestampSource TimestampSource = TimestampSource.Client)
{
    public bool IsSuccess => Outcome == PlcWriteOutcome.Confirmed;
    public PlcQuality Quality => Outcome switch
    {
        PlcWriteOutcome.Confirmed => PlcQuality.Good,
        PlcWriteOutcome.Unknown => PlcQuality.Uncertain,
        _ => PlcQuality.Bad
    };
}

public sealed record BatchReadResult(IReadOnlyList<PlcReadResult<object>> Results)
{
    public bool IsGood => Results.All(r => r.IsGood);
}

public interface IPlcClient : IAsyncDisposable
{
    PlcConnectionState State { get; }
    DriverCapabilities Capabilities { get; }
    Task ConnectAsync(CancellationToken cancellationToken = default);
    Task DisconnectAsync(CancellationToken cancellationToken = default);
    Task<PlcReadResult<T>> ReadAsync<T>(PlcTagRequest tag, CancellationToken cancellationToken = default);
    Task<PlcWriteResult> WriteAsync<T>(PlcTagRequest tag, T value, CancellationToken cancellationToken = default);
    Task<BatchReadResult> ReadManyAsync(IReadOnlyList<PlcTagRequest> tags, CancellationToken cancellationToken = default);
}

public sealed class PlcException : Exception
{
    public PlcError Error { get; }
    public bool WriteMayHaveExecuted { get; }

    public PlcException(PlcError error, bool writeMayHaveExecuted = false, Exception? innerException = null)
        : base(error.Message, innerException)
    {
        Error = error;
        WriteMayHaveExecuted = writeMayHaveExecuted;
    }

    public static PlcException Address(string message) => new(new(PlcErrorKind.Address, message));
    public static PlcException Unsupported(string message) => new(new(PlcErrorKind.Unsupported, message));
    public static PlcException Frame(string message) => new(new(PlcErrorKind.Frame, message));
    public static PlcException Device(uint code, string message) => new(new(PlcErrorKind.Device, message, code));
    public static PlcException Conversion(string message) => new(new(PlcErrorKind.Conversion, message));
    public static PlcException Capacity(string message) => new(new(PlcErrorKind.Capacity, message));
}
