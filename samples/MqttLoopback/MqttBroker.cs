using System.Net;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DBI.Drivers.Mqtt;
using MQTTnet.Packets;
using MQTTnet.Protocol;
using MQTTnet.Server;

namespace Samples.Mqtt;

/// <summary>In-memory test broker. The OS assigns a TLS port on IPv4 loopback only.</summary>
internal sealed class MqttBroker : IAsyncDisposable
{
    readonly MqttServer _broker;
    readonly MqttServerOptions _options;
    readonly X509Certificate2 _ca, _certificate;
    readonly string _secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    int _connects, _subscriptions, _publications;
    public int Port => _options.TlsEndpointOptions.Port;
    public int Connects => Volatile.Read(ref _connects);
    public int Subscriptions => Volatile.Read(ref _subscriptions);
    public int Publications => Volatile.Read(ref _publications);
    public bool HoldPubAck { get; set; }
    public bool DenySubscribe { get; set; }
    public TaskCompletionSource Publication { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public MqttCredentials Login(bool valid = true) => new("loopback", valid ? _secret : Guid.NewGuid().ToString("N"));
    public MqttTls Trust(string target = "localhost") => new()
    {
        TargetHost = target, TrustRoot = _ca, Revocation = X509RevocationMode.NoCheck
    };

    public MqttBroker()
    {
        (_ca, _certificate) = CreateCertificates();
        var factory = new MqttServerFactory();
        _options = factory.CreateServerOptionsBuilder().WithoutDefaultEndpoint()
            .WithEncryptedEndpoint().WithEncryptedEndpointPort(0)
            .WithEncryptedEndpointBoundIPAddress(IPAddress.Loopback)
            .WithEncryptedEndpointBoundIPV6Address(IPAddress.None)
            .WithEncryptionCertificate(_certificate).WithEncryptionSslProtocol(SslProtocols.Tls12 | SslProtocols.Tls13)
            .WithPersistentSessions().Build();
        _broker = factory.CreateMqttServer(_options);
        _broker.ValidatingConnectionAsync += args =>
        {
            Interlocked.Increment(ref _connects);
            if (!args.IsSecureConnection || args.UserName != "loopback" || args.Password != _secret)
                args.ReasonCode = MqttConnectReasonCode.NotAuthorized;
            return Task.CompletedTask;
        };
        _broker.InterceptingSubscriptionAsync += args =>
        {
            Interlocked.Increment(ref _subscriptions);
            if (DenySubscribe)
            {
                args.ProcessSubscription = false;
                args.Response.ReasonCode = MqttSubscribeReasonCode.NotAuthorized;
            }
            return Task.CompletedTask;
        };
        _broker.InterceptingPublishAsync += _ =>
        {
            Interlocked.Increment(ref _publications);
            Publication.TrySetResult();
            return Task.CompletedTask;
        };
        _broker.InterceptingOutboundPacketAsync += args =>
        {
            if (HoldPubAck && args.Packet is MqttPubAckPacket) args.ProcessPacket = false;
            return Task.CompletedTask;
        };
    }

    static (X509Certificate2, X509Certificate2) CreateCertificates()
    {
        var now = DateTimeOffset.UtcNow;
        using var rootKey = RSA.Create(2048);
        var rootRequest = new CertificateRequest("CN=Loopback test CA", rootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        using var issuer = rootRequest.CreateSelfSigned(now.AddHours(-1), now.AddHours(3));
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature |
            X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, true));
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        using var leaf = request.Create(issuer, now.AddMinutes(-5), now.AddHours(2), RandomNumberGenerator.GetBytes(16));
        using var withKey = leaf.CopyWithPrivateKey(key);
        // Windows TLS requires a usable key container for server authentication.
        return (new X509Certificate2(issuer.RawData), new X509Certificate2(withKey.Export(X509ContentType.Pfx)));
    }

    public Task StartAsync() => _broker.StartAsync();
    public Task DisconnectAsync(string clientId) => _broker.DisconnectClientAsync(clientId, new MqttServerClientDisconnectOptions());

    public async ValueTask DisposeAsync()
    {
        try { if (_broker.IsStarted) await _broker.StopAsync(new MqttServerStopOptions()); }
        finally { _broker.Dispose(); _certificate.Dispose(); _ca.Dispose(); }
    }
}
