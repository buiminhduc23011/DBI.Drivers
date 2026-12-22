using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DBI.Drivers.OpcUa;
using Opc.Ua;
using Opc.Ua.Security.Certificates;
using Opc.Ua.Server;

namespace Samples;

internal sealed class UaLoopback : IAsyncDisposable
{
    public const string Namespace = "urn:dbi:simulated:values";
    const string ServerUri = "urn:dbi:simulated:server";
    const string ClientUri = "urn:dbi:simulated:client";
    readonly ITelemetryContext _telemetry = DefaultTelemetry.Create(_ => { });
    readonly X509Certificate2 _serverCert = CreateCertificate(ServerUri, "LoopbackServer");
    readonly X509Certificate2 _clientCert = CreateCertificate(ClientUri, "LoopbackClient");
    readonly string _root = Path.Combine(AppContext.BaseDirectory, "ua-test-" + Guid.NewGuid().ToString("N"));
    readonly byte[] _secret = System.Text.Encoding.ASCII.GetBytes(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)));
    DemoServer? _server;
    public Uri Endpoint { get; }
    public int Releases => _server!.Releases;
    public int NextCalls => _server!.NextCalls;
    public int Writes => _server!.Writes;
    public int CounterReads => _server!.CounterReads;
    public int RejectReads { set => _server!.RejectReads = value; }
    public Task WriteApplied => _server!.WriteApplied.Task;
    public bool HoldWriteReply { set => _server!.HoldWriteReply = value; }
    public void ReleaseWriteReply() => _server!.ReleaseWrite.TrySetResult();
    public int SubscriptionCount => _server!.CurrentInstance.SubscriptionManager.GetSubscriptions().Count;
    public int NamespaceIndex => _server!.CurrentInstance.NamespaceUris.GetIndex(Namespace);
    public static OpcUaNode Counter => new("counter", "s=Counter", Namespace);
    public static OpcUaNode Folder => new("folder", "s=Folder", Namespace);
    public UserIdentity Login(bool valid) => new("reader", valid ? _secret.ToArray() : RandomNumberGenerator.GetBytes(16));
    public UserIdentity CertificateIdentity() => new(_clientCert);

    public UaLoopback()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        Endpoint = new($"opc.tcp://127.0.0.1:{port}/DBI");
    }

    static X509Certificate2 CreateCertificate(string uri, string name) =>
        // The SDK substitutes the local host name when validating a loopback endpoint.
        CertificateFactory.CreateCertificate(uri, name, "CN=" + name, ["127.0.0.1", "localhost", Dns.GetHostName()])
            .SetLifeTime(TimeSpan.FromDays(2)).SetRSAKeySize(2048).CreateForRSA();

    public OpcUaOptions Options(IUserIdentity? identity = null, string policy = SecurityPolicies.Basic256Sha256,
        int retries = 0, int timeoutMs = 5000) => new()
    {
        Endpoint = Endpoint,
        ApplicationUri = ClientUri,
        ApplicationCertificate = _clientCert,
        PkiDirectory = Path.Combine(_root, "client"),
        Identity = identity ?? new UserIdentity(),
        ReadRetries = retries,
        OperationTimeout = TimeSpan.FromMilliseconds(timeoutMs),
        SecurityPolicyUri = policy
    };

    public void TrustServer() => Trust("client", _serverCert);

    void Trust(string side, X509Certificate2 certificate)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, side, "trusted", "certs"));
        File.WriteAllBytes(Path.Combine(dir.FullName, certificate.Thumbprint + ".der"), certificate.RawData);
    }

    public async Task StartAsync(bool shifted = false)
    {
        Trust("server", _clientCert);
        var config = new ApplicationConfiguration(_telemetry)
        {
            ApplicationName = "LoopbackServer",
            ApplicationUri = ServerUri,
            ProductUri = "urn:dbi:simulated",
            ApplicationType = ApplicationType.Server,
            SecurityConfiguration = new SecurityConfiguration
            {
                ApplicationCertificate = new CertificateIdentifier(_serverCert),
                TrustedPeerCertificates = TrustList("trusted"),
                TrustedIssuerCertificates = TrustList("issuers"),
                TrustedUserCertificates = TrustList("trusted"),
                UserIssuerCertificates = TrustList("issuers"),
                RejectedCertificateStore = new CertificateStoreIdentifier { StoreType = "Directory", StorePath = Path.Combine(_root, "server", "rejected") },
                AutoAcceptUntrustedCertificates = false,
                AddAppCertToTrustedStore = false,
                RejectSHA1SignedCertificates = true,
                MinimumCertificateKeySize = 2048
            },
            TransportQuotas = new TransportQuotas { OperationTimeout = 5000 },
            ServerConfiguration = new ServerConfiguration
            {
                BaseAddresses = [Endpoint.AbsoluteUri],
                ShutdownDelay = 0,
                MinSessionTimeout = 1000,
                MaxSessionTimeout = 120000,
                MaxBrowseContinuationPoints = 4,
                OperationLimits = new OperationLimits { MaxNodesPerWrite = 3 },
                SecurityPolicies =
                [
                    new ServerSecurityPolicy { SecurityMode = MessageSecurityMode.SignAndEncrypt, SecurityPolicyUri = SecurityPolicies.Basic256Sha256 }
                ],
                UserTokenPolicies =
                [
                    new UserTokenPolicy(UserTokenType.Anonymous),
                    new UserTokenPolicy(UserTokenType.UserName),
                    new UserTokenPolicy(UserTokenType.Certificate)
                ]
            }
        };
        await config.ValidateAsync(ApplicationType.Server);
        _server = new DemoServer(shifted, _secret);
        await _server.StartAsync(config);
        var bound = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
            .Where(e => e.Port == Endpoint.Port).ToArray();
        if (bound.Length == 0 || bound.Any(e => !IPAddress.IsLoopback(e.Address)))
            throw new InvalidOperationException("Loopback listener required.");
    }

    CertificateTrustList TrustList(string name) => new() { StoreType = "Directory", StorePath = Path.Combine(_root, "server", name) };

    public async Task StopAsync()
    {
        var server = _server;
        _server = null;
        if (server == null) return;
        try { await server.StopAsync(); }
        finally { server.Dispose(); }
    }

    public async ValueTask DisposeAsync()
    {
        try { await StopAsync(); }
        finally
        {
            CryptographicOperations.ZeroMemory(_secret);
            _serverCert.Dispose();
            _clientCert.Dispose();
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }
    }

    sealed class DemoServer(bool shifted, byte[] secret) : StandardServer
    {
        internal int NextCalls;
        internal int Releases;
        internal int Writes;
        internal int CounterReads;
        internal int RejectReads;
        public override Task<ReadResponse> ReadAsync(SecureChannelContext context, RequestHeader header,
            double maxAge, TimestampsToReturn timestamps, ReadValueIdCollection nodes, CancellationToken ct)
        {
            if (nodes.Any(n => Equals(n.NodeId.Identifier, "Counter")))
            {
                Interlocked.Increment(ref CounterReads);
                if (Interlocked.Decrement(ref RejectReads) >= 0)
                    throw new ServiceResultException(StatusCodes.BadSessionIdInvalid);
            }
            return base.ReadAsync(context, header, maxAge, timestamps, nodes, ct);
        }

        internal volatile bool HoldWriteReply;
        internal TaskCompletionSource WriteApplied { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ReleaseWrite { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async Task<WriteResponse> WriteAsync(SecureChannelContext context, RequestHeader header,
            WriteValueCollection nodes, CancellationToken ct)
        {
            Interlocked.Increment(ref Writes);
            var result = await base.WriteAsync(context, header, nodes, ct);
            WriteApplied.TrySetResult();
            if (HoldWriteReply) await ReleaseWrite.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
            return result;
        }

        protected override MasterNodeManager CreateMasterNodeManager(IServerInternal server, ApplicationConfiguration config)
            => new(server, config, null, new INodeManager[] { new DemoNodes(server, config, shifted) });

        protected override void OnServerStarted(IServerInternal server)
        {
            base.OnServerStarted(server);
            server.SessionManager.ImpersonateUser += (_, args) =>
            {
                if (args.NewIdentity is UserNameIdentityToken user &&
                    (user.UserName != "reader" || !user.DecryptedPassword.SequenceEqual(secret)))
                    throw new ServiceResultException(StatusCodes.BadUserAccessDenied);
                args.Identity = new UserIdentity(args.NewIdentity);
            };
        }

        public override Task<BrowseNextResponse> BrowseNextAsync(SecureChannelContext context, RequestHeader header,
            bool releaseContinuationPoints, ByteStringCollection points, CancellationToken ct)
        {
            if (releaseContinuationPoints) Interlocked.Increment(ref Releases);
            else Interlocked.Increment(ref NextCalls);
            return base.BrowseNextAsync(context, header, releaseContinuationPoints, points, ct);
        }
    }

    sealed class DemoNodes : CustomNodeManager2
    {
        public DemoNodes(IServerInternal server, ApplicationConfiguration config, bool shifted)
            : base(server, config, shifted ? ["urn:dbi:simulated:extra", Namespace] : [Namespace]) { }

        public override void CreateAddressSpace(IDictionary<NodeId, IList<IReference>> externalReferences)
        {
            ushort ns = NamespaceIndexes[^1];
            var folder = new FolderState(null)
            {
                NodeId = new("Folder", ns), BrowseName = new("Folder", ns), DisplayName = "Folder",
                TypeDefinitionId = ObjectTypeIds.FolderType, ReferenceTypeId = ReferenceTypeIds.Organizes
            };
            folder.AddReference(ReferenceTypeIds.Organizes, true, ObjectIds.ObjectsFolder);
            if (!externalReferences.TryGetValue(ObjectIds.ObjectsFolder, out var refs))
                externalReferences[ObjectIds.ObjectsFolder] = refs = new List<IReference>();
            refs.Add(new NodeStateReference(ReferenceTypeIds.Organizes, false, folder.NodeId));
            foreach (var name in new[] { "Counter", "Fixed", "A", "B", "C" })
            {
                byte access = name == "Fixed" ? AccessLevels.CurrentRead : AccessLevels.CurrentReadOrWrite;
                var variable = new BaseDataVariableState(folder)
                {
                    NodeId = new(name, ns), BrowseName = new(name, ns), DisplayName = name, SymbolicName = name,
                    ReferenceTypeId = ReferenceTypeIds.HasComponent, TypeDefinitionId = VariableTypeIds.BaseDataVariableType,
                    DataType = DataTypeIds.UInt16, ValueRank = ValueRanks.Scalar,
                    AccessLevel = access, UserAccessLevel = access, Value = (ushort)17,
                    StatusCode = StatusCodes.Good, Timestamp = DateTime.UtcNow
                };
                folder.AddChild(variable);
            }
            AddPredefinedNode(SystemContext, folder);
        }
    }
}
