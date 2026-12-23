using System.Security.Cryptography.X509Certificates;
using System.Text;
using DBI.Drivers.Core;
using MQTTnet;
using MQTTnet.Formatter;

namespace DBI.Drivers.Mqtt;

public enum MqttVersion { V311, V5 }
public enum MqttQos : byte { AtMostOnce, AtLeastOnce, ExactlyOnce }
public enum MqttDirection { Subscribe, Publish, Both }
public enum MqttPublishOutcome { NotSent, Sent, Acknowledged, Rejected, Unknown }

/// <summary>Exact case-sensitive route. Inbound and outbound use the selected QoS.</summary>
public sealed record MqttTopic(string Id, string Name, MqttDirection Direction, MqttQos Qos);

public sealed record MqttPublication(string Id, MqttPublishOutcome Outcome, PlcError? Error,
    DateTimeOffset TimestampUtc, ushort? PacketId = null, byte? ReasonCode = null);

public sealed record MqttDelivery(string Id, string Topic, ReadOnlyMemory<byte> Payload, MqttQos Qos,
    bool Retained, bool Duplicate, ushort PacketId, DateTimeOffset TimestampUtc, int Generation);

/// <summary>Caller owns certificates. A private trust root replaces system roots for this client only.</summary>
public sealed class MqttTls
{
    public string? TargetHost { get; init; }
    public X509Certificate2? TrustRoot { get; init; }
    public X509Certificate2? ClientCertificate { get; init; }
    public X509RevocationMode Revocation { get; init; } = X509RevocationMode.Online;
}

public sealed class MqttCredentials(string username, string password)
{
    internal string Username { get; } = username;
    internal string Password { get; } = password;
    public override string ToString() => "[MQTT credentials]";
}

public sealed class MqttConfiguration(string host, int port, string clientId, MqttVersion version)
{
    public string Host { get; } = host;
    public int Port { get; } = port;
    public string ClientId { get; } = clientId;
    public MqttVersion Version { get; } = version;
    public MqttTls? Tls { get; init; } = new();
    public MqttCredentials? Credentials { get; init; }
    public bool PersistentSession { get; init; }
    public uint SessionExpirySeconds { get; init; }
    public int KeepAliveSeconds { get; init; } = 30;
    public int ReconnectAttempts { get; init; }
    public TimeSpan ReconnectDelay { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan TransactionTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public int MaxPending { get; init; } = 32;
    public int MaxPacketBytes { get; init; } = 65536;
    public int QueueCapacity { get; init; } = 64;
    // During resubscription there may be both old (generation-tagged) messages in the public
    // channel and new deliveries awaiting SUBACK. Reserve space for both.
    internal int SdkQueueCapacity => Math.Min(64, 64 * 1024 * 1024 / MaxPacketBytes - 2 * QueueCapacity - MaxPending);

    static readonly UTF8Encoding Utf8 = new(false, true);

    internal static int TextSize(string? text, int limit, string field)
    {
        if (string.IsNullOrEmpty(text) || text.Length > limit ||
            text.Any(c => char.IsControl(c) || c is '\uFFFE' or '\uFFFF'))
            throw new ArgumentException($"Invalid MQTT {field}.");
        try
        {
            int count = Utf8.GetByteCount(text);
            return count <= limit ? count : throw new ArgumentException($"MQTT {field} is too long.");
        }
        catch (EncoderFallbackException) { throw new ArgumentException($"Invalid MQTT {field} encoding."); }
    }

    internal void Validate()
    {
        new PlcConnectionOptions(Host, Port)
        {
            ConnectTimeout = ConnectTimeout, TransactionTimeout = TransactionTimeout, MaxPending = MaxPending
        }.Validate();
        int connectSize = 17 + TextSize(ClientId, 256, "client ID");
        if (Version == MqttVersion.V5) connectSize += PersistentSession ? 14 : 9;
        if (!Enum.IsDefined(Version) || KeepAliveSeconds is < 1 or > 65535 ||
            ReconnectAttempts is < 0 or > 10 || ReconnectDelay < TimeSpan.FromMilliseconds(10) ||
            ReconnectDelay > TimeSpan.FromMinutes(1))
            throw new ArgumentException("Invalid MQTT version, keep alive or reconnect policy.");
        if (SessionExpirySeconds != 0 && (Version == MqttVersion.V311 || !PersistentSession) ||
            Version == MqttVersion.V5 && PersistentSession && SessionExpirySeconds == 0)
            throw new ArgumentException("Use a non-zero session expiry only for persistent MQTT 5 sessions.");
        if (MaxPacketBytes is < 512 or > 1048576 || QueueCapacity is < 1 or > 4096 ||
            SdkQueueCapacity < 1)
            throw new ArgumentException("MQTT packet or queue budget exceeded.");
        if (Credentials != null)
        {
            if (Tls == null) throw new ArgumentException("MQTT credentials require TLS.");
            connectSize += 4 + TextSize(Credentials.Username, 512, "username") + TextSize(Credentials.Password, 4096, "password");
        }
        if (connectSize > MaxPacketBytes) throw new ArgumentException("MQTT CONNECT exceeds configured maximum.");
        if (Tls != null && (!Enum.IsDefined(Tls.Revocation) ||
            Tls.TargetHost != null && Uri.CheckHostName(Tls.TargetHost) == UriHostNameType.Unknown ||
            Tls.ClientCertificate is { HasPrivateKey: false }))
            throw new ArgumentException("Invalid MQTT TLS configuration.");
    }

    internal MqttClientOptions Build(PlcSessionServices services, bool cleanStart)
    {
        var options = new MqttClientOptionsBuilder().WithTcpServer(Host, Port).WithClientId(ClientId)
            .WithProtocolVersion(Version == MqttVersion.V5 ? MqttProtocolVersion.V500 : MqttProtocolVersion.V311)
            .WithCleanStart(cleanStart)
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(KeepAliveSeconds)).WithTimeout(TransactionTimeout);
        if (Version == MqttVersion.V5)
            options.WithSessionExpiryInterval(SessionExpirySeconds).WithMaximumPacketSize((uint)MaxPacketBytes)
                .WithReceiveMaximum((ushort)Math.Min(QueueCapacity, SdkQueueCapacity));
        if (services.OpenStream != null) options.WithStreamProvider(new StreamProvider(services.OpenStream));
        if (Credentials != null) options.WithCredentials(Credentials.Username, Credentials.Password);
        if (Tls != null)
        {
            options.WithTlsOptions(t =>
            {
                t.UseTls().WithTargetHost(Tls.TargetHost ?? Host).WithRevocationMode(Tls.Revocation);
                if (Tls.TrustRoot != null) t.WithTrustChain(new X509Certificate2Collection(Tls.TrustRoot));
                if (Tls.ClientCertificate != null) t.WithClientCertificates(new X509Certificate2Collection(Tls.ClientCertificate));
            });
        }
        return options.Build();
    }

    sealed class StreamProvider(Func<CancellationToken, ValueTask<Stream>> open) : MQTTnet.Channel.IMqttClientStreamProvider
    {
        public Task<Stream> ConnectAsync(System.Net.EndPoint brokerEndPoint, CancellationToken cancellationToken) =>
            open(cancellationToken).AsTask();
    }
}
