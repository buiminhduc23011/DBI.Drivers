using DBI.Drivers.Core;
using DBI.Drivers.OpcUa;
using Opc.Ua;
using Samples;

namespace DBI.Drivers.Tests.Loopback;

public class OpcUaTests
{
    [Fact]
    public async Task Rejects_untrusted_server_and_mismatched_policy_without_downgrade()
    {
        await using var server = new UaLoopback();
        await server.StartAsync();
        await using var client = new OpcUaClient(server.Options());
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        var unknown = await Assert.ThrowsAsync<ServiceResultException>(() => client.ConnectAsync());
        Assert.Contains(unknown.StatusCode, new uint[] { StatusCodes.BadCertificateUntrusted, StatusCodes.BadSecurityChecksFailed });
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        server.TrustServer();
        await using var other = new OpcUaClient(server.Options(policy: SecurityPolicies.Aes256_Sha256_RsaPss));
        var policy = await Assert.ThrowsAsync<ServiceResultException>(() => other.ConnectAsync());
        Assert.Equal(StatusCodes.BadSecurityPolicyRejected, policy.StatusCode);
        await client.ConnectAsync();
        Assert.Equal(PlcConnectionState.Communicating, client.State);
        await client.DisposeAsync();
        await client.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.ConnectAsync());
    }

    [Fact]
    public async Task Identity_cannot_be_used_on_cleartext()
    {
        await using var server = new UaLoopback();
        var valid = server.Options();
        Assert.Throws<ArgumentException>(() => new OpcUaClient(new()
        {
            ApplicationUri = valid.ApplicationUri,
            ApplicationCertificate = valid.ApplicationCertificate,
            PkiDirectory = valid.PkiDirectory,
            Endpoint = server.Endpoint,
            Identity = server.Login(true),
            SecurityMode = MessageSecurityMode.None,
            SecurityPolicyUri = SecurityPolicies.None
        }));
    }

    [Fact]
    public async Task User_and_certificate_identities_are_checked()
    {
        await using var server = new UaLoopback();
        await server.StartAsync();
        server.TrustServer();
        await using (var invalid = new OpcUaClient(server.Options(server.Login(false))))
        {
            var error = await Assert.ThrowsAsync<ServiceResultException>(() => invalid.ConnectAsync());
            Assert.Contains(error.StatusCode, new uint[] { StatusCodes.BadUserAccessDenied, StatusCodes.BadIdentityTokenRejected, StatusCodes.BadIdentityTokenInvalid });
        }
        foreach (var identity in new[] { server.Login(true), server.CertificateIdentity() })
        {
            await using var client = new OpcUaClient(server.Options(identity));
            await client.ConnectAsync();
            Assert.Equal((ushort)17, (await client.ReadAsync<ushort>(UaLoopback.Counter)).GetValueOrThrow());
        }
    }

    [Fact]
    public async Task Browse_next_release_and_partial_node_status_with_both_timestamps()
    {
        await using var server = new UaLoopback();
        await server.StartAsync();
        server.TrustServer();
        await using var client = new OpcUaClient(server.Options());
        await client.ConnectAsync();
        var page = await client.BrowseAsync(UaLoopback.Folder, 1, 2);
        Assert.Equal(2, page.Count);
        Assert.True(server.NextCalls > 0);
        Assert.Equal(1, server.Releases);
        var all = await client.BrowseAsync(UaLoopback.Folder, 2);
        Assert.Equal(5, all.Count);
        Assert.Equal(5, all.Select(x => x.NodeId).Distinct().Count());
        Assert.All(all, item => Assert.Equal(UaLoopback.Namespace, item.NamespaceUri));
        var counter = Assert.Single(all, n => n.Name == "Counter");
        var fromBrowse = new OpcUaNode("from-browse", counter.NodeId, counter.NamespaceUri);
        var concurrent = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => client.ReadAsync<ushort>(fromBrowse)));
        Assert.All(concurrent, r => Assert.Equal((ushort)17, r.GetValueOrThrow()));
        var good = UaLoopback.Counter;
        var missing = new OpcUaNode("missing", "s=DoesNotExist", UaLoopback.Namespace);
        var readOnly = new OpcUaNode("fixed", "s=Fixed", UaLoopback.Namespace);
        var malformed = new OpcUaNode("bad", "x=invalid");
        var oversized = await client.WriteManyAsync(Enumerable.Repeat(new OpcUaWrite(good, (ushort)10), 4).ToArray());
        Assert.All(oversized, w => Assert.Equal(PlcWriteOutcome.NotSent, w.Outcome));
        Assert.Equal(0, server.Writes);
        var result = await client.WriteManyAsync([new(good, (ushort)33), new(missing, 1), new(readOnly, (ushort)44),
            new(malformed, 1), new(good, float.NaN)]);
        Assert.True(result[0].IsSuccess);
        Assert.Equal(PlcWriteOutcome.Rejected, result[1].Outcome);
        Assert.Equal(StatusCodes.BadNodeIdUnknown, result[1].Error?.NativeCode);
        Assert.Equal(PlcWriteOutcome.Rejected, result[2].Outcome);
        Assert.Equal(PlcWriteOutcome.NotSent, result[3].Outcome);
        Assert.Equal(PlcErrorKind.Conversion, result[4].Error?.Kind);

        var read = await client.ReadManyAsync([missing, good, readOnly, malformed, good, good with { NamespaceUri = "urn:missing" }]);
        Assert.Equal(StatusCodes.BadNodeIdUnknown, read[0].Status.Code);
        Assert.Null(read[0].Value);
        Assert.Equal((ushort)33, read[1].Value);
        Assert.NotNull(read[1].SourceTimestamp);
        Assert.NotNull(read[1].ServerTimestamp);
        Assert.Equal(TimestampSource.Device, read[1].TimestampSource);
        Assert.Equal((ushort)17, read[2].Value);
        Assert.Equal(StatusCodes.BadNodeIdInvalid, read[3].Status.Code);
        Assert.Equal(read[1].Value, read[4].Value);
        Assert.Equal(StatusCodes.BadNodeIdUnknown, read[5].Status.Code);
        Assert.Equal(PlcErrorKind.Conversion, (await client.ReadAsync<bool>(good)).Error?.Kind);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(good, (ushort)9, cancelled.Token)).Outcome);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ReadManyAsync([good], cancelled.Token));
        Assert.Equal((ushort)33, (await client.ReadAsync<ushort>(good)).GetValueOrThrow());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Timeout_or_cancel_after_server_applied_write_is_unknown_and_not_replayed(bool cancelEarly)
    {
        await using var server = new UaLoopback();
        await server.StartAsync();
        server.TrustServer();
        server.HoldWriteReply = true;
        await using var client = new OpcUaClient(server.Options(retries: 1, timeoutMs: cancelEarly ? 5000 : 1500));
        await client.ConnectAsync();
        using var cancel = new CancellationTokenSource();
        var pending = client.WriteAsync(UaLoopback.Counter, (ushort)33, cancel.Token);
        await server.WriteApplied.WaitAsync(TimeSpan.FromSeconds(5));
        if (cancelEarly) await cancel.CancelAsync();
        try
        {
            var write = await pending.WaitAsync(TimeSpan.FromSeconds(7));
            Assert.Equal(PlcWriteOutcome.Unknown, write.Outcome);
            Assert.Equal(cancelEarly ? PlcErrorKind.Cancelled : PlcErrorKind.Timeout, write.Error?.Kind);
        }
        finally { server.ReleaseWriteReply(); }
        Assert.Equal(1, server.Writes);
        Assert.Equal((ushort)33, (await client.ReadAsync<ushort>(UaLoopback.Counter)).GetValueOrThrow());
    }

    [Fact]
    public async Task Service_session_failure_retries_once_and_only_for_reads()
    {
        await using var server = new UaLoopback();
        await server.StartAsync();
        server.TrustServer();
        await using var client = new OpcUaClient(server.Options(retries: 1, timeoutMs: 12000));
        await client.ConnectAsync();
        server.RejectReads = 1;
        Assert.Equal((ushort)17, (await client.ReadAsync<ushort>(UaLoopback.Counter)).GetValueOrThrow());
        Assert.Equal(2, server.CounterReads);
        server.RejectReads = 2;
        var error = await Assert.ThrowsAsync<ServiceResultException>(() => client.ReadAsync<ushort>(UaLoopback.Counter));
        Assert.Equal(StatusCodes.BadSessionIdInvalid, error.StatusCode);
        Assert.Equal(4, server.CounterReads);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(UaLoopback.Counter, (ushort)10)).Outcome);
        Assert.Equal(0, server.Writes);
    }

    [Fact]
    public async Task Session_loss_namespace_change_and_subscription_recovery_do_not_duplicate()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var ct = deadline.Token;
        await using var server = new UaLoopback();
        await server.StartAsync();
        server.TrustServer();
        int previous = server.NamespaceIndex;
        await using var client = new OpcUaClient(server.Options());
        await client.ConnectAsync(ct);
        var tag = UaLoopback.Counter;
        await using var watch = await client.SubscribeAsync(tag, new(100, 50, 8, 1d), ct);
        await Assert.ThrowsAsync<ArgumentException>(() => client.SubscribeAsync(tag, cancellationToken: ct));
        Assert.Equal((ushort)17, (await watch.Events.ReadAsync(ct)).Value!.Value);
        Assert.True((await client.WriteAsync(tag, (ushort)21, ct)).IsSuccess);
        Assert.Equal((ushort)21, (await watch.Events.ReadAsync(ct)).Value!.Value);
        Assert.Equal(1, server.SubscriptionCount);
        await server.StopAsync();
        await server.StartAsync(shifted: true);
        Assert.NotEqual(previous, server.NamespaceIndex);
        await client.ReconnectAsync(ct);
        Assert.True((await watch.Events.ReadAsync(ct)).Gap);
        Assert.Equal((ushort)17, (await watch.Events.ReadAsync(ct)).Value!.Value);
        Assert.Equal((ushort)17, (await client.ReadAsync<ushort>(tag, ct)).GetValueOrThrow());
        Assert.Equal(1, server.SubscriptionCount);
        Assert.Equal(1, client.WatchCount);
        await client.ConnectAsync(ct);
        Assert.Equal(1, server.SubscriptionCount);
        await watch.DisposeAsync();
        Assert.Equal(0, client.WatchCount);
        Assert.Equal(0, server.SubscriptionCount);
        await watch.Events.Completion.WaitAsync(ct);
        await client.DisconnectAsync(ct);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }
}
