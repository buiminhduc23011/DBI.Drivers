namespace DBI.Drivers.Core;

public sealed record PlcConnectionOptions(string Host, int Port)
{
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan TransactionTimeout { get; init; } = TimeSpan.FromSeconds(3);
    public int ReadRetries { get; init; }
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromMilliseconds(100);
    public int MaxPending { get; init; } = 32;

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Host) || Host.Length > 255 || Uri.CheckHostName(Host) == UriHostNameType.Unknown)
            throw new ArgumentException("Specify an IP address or a DNS host name.", nameof(Host));
        if (Port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(Port));
        if (ReadRetries is < 0 or > 3) throw new ArgumentOutOfRangeException(nameof(ReadRetries));
        if (MaxPending is < 1 or > 1024) throw new ArgumentOutOfRangeException(nameof(MaxPending));
        CheckTimeout(ConnectTimeout, nameof(ConnectTimeout));
        CheckTimeout(TransactionTimeout, nameof(TransactionTimeout));
        CheckTimeout(RetryDelay, nameof(RetryDelay));
    }

    static void CheckTimeout(TimeSpan value, string name)
    {
        if (value < TimeSpan.FromMilliseconds(1) || value > TimeSpan.FromMinutes(10))
            throw new ArgumentOutOfRangeException(name);
    }
}

public enum TrafficDirection { Transmit, Receive, Completed }
public sealed record PlcTraffic(long RequestId, TrafficDirection Direction, int ByteCount, TimeSpan Elapsed,
    PlcError? Error = null);

/// <summary>Use a non-blocking sink, for example a bounded ChannelWriter. Frames and credentials are never included.</summary>
public interface IPlcTrafficSource
{
    System.Threading.Channels.ChannelReader<PlcTraffic>? Traffic { get; }
}

public sealed record PlcSessionServices
{
    public TimeProvider Clock { get; init; } = TimeProvider.System;
    /// <summary>Returns a new connected duplex stream, owned by the session. Must honor cancellation.</summary>
    public Func<CancellationToken, ValueTask<Stream>>? OpenStream { get; init; }
    public int TrafficCapacity { get; init; }
}
