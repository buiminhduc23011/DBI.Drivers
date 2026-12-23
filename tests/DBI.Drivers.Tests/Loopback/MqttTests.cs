using System.Net.Sockets;
using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.Mqtt;
using Samples.Mqtt;
using static DBI.Drivers.Tests.Loopback.TcpPeer;
using static DBI.Drivers.Mqtt.MqttQos;

namespace DBI.Drivers.Tests.Loopback;

public sealed class MqttTests
{
    const string Connect311 = "10 0D 00044D515454 0402 001E 000141";
    const string ConnAck311 = "20020000";
    const string Connect5 = "1016 00044D515454 0502 001E 08 210040 2700000200 000141";
    const string ConnAck5 = "2003000000";
    const string Disconnect5 = "E0020000";
    static MqttConfiguration Plain5(TcpPeer peer) => new("127.0.0.1", peer.Port, "A", MqttVersion.V5)
        { Tls = null, MaxPacketBytes = 512, TransactionTimeout = TimeSpan.FromSeconds(2) };
    static readonly MqttTopic Route = new("level", "s", MqttDirection.Both, AtLeastOnce);
    static readonly MqttTopic Out = new("out", "s", MqttDirection.Publish, AtLeastOnce);
    static MqttConfiguration Plain(TcpPeer peer, int milliseconds = 2000) =>
        new("127.0.0.1", peer.Port, "A", MqttVersion.V311)
        {
            Tls = null, TransactionTimeout = TimeSpan.FromMilliseconds(milliseconds), MaxPacketBytes = 512
        };

    static MqttConfiguration Secure(MqttBroker broker, MqttVersion version, string clientId,
        bool resume = false, int retries = 0, int timeout = 3000, int queue = 16) =>
        new("127.0.0.1", broker.Port, clientId, version)
        {
            Tls = broker.Trust(), Credentials = broker.Login(), PersistentSession = resume,
            SessionExpirySeconds = version == MqttVersion.V5 && resume ? 600u : 0u,
            ReconnectAttempts = retries, ReconnectDelay = TimeSpan.FromMilliseconds(50),
            QueueCapacity = queue, TransactionTimeout = TimeSpan.FromMilliseconds(timeout)
        };

    static async Task UntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(7));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }

    [Theory]
    [InlineData("")]
    [InlineData("room/#")]
    [InlineData("room/+")]
    [InlineData("$share/group/topic")]
    [InlineData("room/\0switch")]
    [InlineData("room/\nswitch")]
    public void Reject_ambiguous_or_invalid_route(string topic)
    {
        var config = new MqttConfiguration("127.0.0.1", 8883, "id", MqttVersion.V5);
        Assert.Throws<ArgumentException>(() => new MqttTopicClient(config, [Route with { Name = topic }]));
    }

    [Fact]
    public void Configuration_constraints_and_redacted_secrets()
    {
        var login = new MqttCredentials(Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"));
        Assert.Equal("[MQTT credentials]", login.ToString());
        var config = new MqttConfiguration("127.0.0.1", 8883, "id", MqttVersion.V5);
        Assert.Throws<ArgumentException>(() => new MqttTopicClient(config, [Route, Out]));
        Assert.Throws<ArgumentException>(() => new MqttTopicClient(config, [Route, Route with { Name = "t" }]));
        Assert.Throws<ArgumentException>(() => new MqttTopicClient(config, []));
        foreach (var bad in new MqttConfiguration[]
        {
            new("127.0.0.1", 1883, "id", MqttVersion.V311) { Tls = null, Credentials = login },
            new("127.0.0.1", 1883, "id", MqttVersion.V311) { SessionExpirySeconds = 60, PersistentSession = true },
            new("127.0.0.1", 1883, "id", MqttVersion.V5) { PersistentSession = true },
            new("127.0.0.1", 1883, "id", MqttVersion.V5) { QueueCapacity = 1024, MaxPacketBytes = 1048576 },
            new("127.0.0.1", 1883, "id", MqttVersion.V311) { MaxPacketBytes = 1 },
            new("127.0.0.1", 1883, "id", MqttVersion.V5) { ReconnectAttempts = 11 }
        })
            Assert.Throws<ArgumentException>(() => new MqttTopicClient(bad, [Route]));
    }

    [Fact]
    public async Task Disconnected_unknown_route_oversize_pre_cancelled_and_disposed_never_connect()
    {
        await using var peer = new TcpPeer();
        await using var client = new MqttTopicClient(Plain(peer), [Route, new("reader", "a", MqttDirection.Subscribe, AtMostOnce)]);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        Assert.Equal(PlcErrorKind.Disconnected, (await client.PublishAsync("level", default)).Error?.Kind);
        Assert.Equal(PlcErrorKind.Address, (await client.PublishAsync("LEVEL", default)).Error?.Kind);
        Assert.Equal(MqttPublishOutcome.NotSent, (await client.PublishAsync("reader", default)).Outcome);
        Assert.Equal(PlcErrorKind.Capacity, (await client.PublishAsync("level", new byte[512])).Error?.Kind);
        using var ct = new CancellationTokenSource();
        await ct.CancelAsync();
        var cancelled = await client.PublishAsync("level", default, cancellationToken: ct.Token);
        Assert.Equal(MqttPublishOutcome.NotSent, cancelled.Outcome);
        Assert.Equal(PlcErrorKind.Cancelled, cancelled.Error?.Kind);
        await client.DisposeAsync();
        await client.DisposeAsync();
        Assert.Equal(PlcConnectionState.Disposed, client.State);
        Assert.Equal(PlcErrorKind.Disposed, (await client.PublishAsync("level", default)).Error?.Kind);
        Assert.True(client.Messages.Completion.IsCompleted);
        Assert.False(peer.Pending);
    }

    [Theory]
    [InlineData(MqttVersion.V311)]
    [InlineData(MqttVersion.V5)]
    public async Task Tls_all_qos_retained_replay_and_delete_and_persistent_session(MqttVersion version)
    {
        await using var broker = new MqttBroker();
        await broker.StartAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = cts.Token;
        MqttTopic[] topics = [Route, new("event", "e", MqttDirection.Both, AtMostOnce), new("item", "i", MqttDirection.Both, ExactlyOnce)];
        await using var client = new MqttTopicClient(Secure(broker, version, "producer", resume: true), topics);
        await client.ConnectAsync(ct);
        Assert.False(client.SessionPresent);
        Assert.Equal(PlcConnectionState.Communicating, client.State);
        var sends = await Task.WhenAll(topics.Select(t => client.PublishAsync(t.Id,
            Encoding.UTF8.GetBytes(t.Name), t == Route, ct)));
        Assert.Equal(MqttPublishOutcome.Acknowledged, sends[0].Outcome);
        Assert.Equal(MqttPublishOutcome.Sent, sends[1].Outcome);
        Assert.Equal(MqttPublishOutcome.Acknowledged, sends[2].Outcome);
        var delivered = new List<MqttDelivery>();
        for (int i = 0; i < topics.Length; i++) delivered.Add(await client.Messages.ReadAsync(ct));
        foreach (var topic in topics)
        {
            var msg = delivered.Single(v => v.Id == topic.Id);
            Assert.Equal(topic.Qos, msg.Qos);
            Assert.Equal(topic.Name, Encoding.UTF8.GetString(msg.Payload.Span));
            Assert.Equal(TimeSpan.Zero, msg.TimestampUtc.Offset);
        }
        Assert.Equal(3, broker.Subscriptions);
        await client.ReconnectAsync(ct);
        Assert.True(client.SessionPresent);
        Assert.Equal(2, client.Generation);
        Assert.Equal(3, broker.Subscriptions);
        await using var reader = new MqttTopicClient(Secure(broker, version, "consumer"), [Route with { Direction = MqttDirection.Subscribe }]);
        await reader.ConnectAsync(ct);
        var retained = await reader.Messages.ReadAsync(ct);
        Assert.True(retained.Retained);
        Assert.Equal("s", Encoding.UTF8.GetString(retained.Payload.Span));
        var clear = await client.PublishAsync("level", ReadOnlyMemory<byte>.Empty, true, ct);
        Assert.Equal(MqttPublishOutcome.Acknowledged, clear.Outcome);
        Assert.True((await reader.Messages.ReadAsync(ct)).Payload.IsEmpty);
        await reader.ReconnectAsync(ct);
        Assert.False(reader.SessionPresent);
        await client.PublishAsync("level", new byte[] { 3 }, false, ct);
        Assert.Equal(new byte[] { 3 }, (await reader.Messages.ReadAsync(ct)).Payload.ToArray());
    }

    [Theory]
    [InlineData("trust")]
    [InlineData("name")]
    [InlineData("login")]
    [InlineData("subscription")]
    public async Task Authentication_or_subscription_failure_does_not_downgrade(string fault)
    {
        await using var broker = new MqttBroker { DenySubscribe = fault == "subscription" };
        await broker.StartAsync();
        var config = new MqttConfiguration("127.0.0.1", broker.Port, "reject", MqttVersion.V5)
        {
            Credentials = broker.Login(fault != "login"),
            Tls = fault switch
            {
                "trust" => new MqttTls(), "name" => broker.Trust("mismatch.invalid"), _ => broker.Trust()
            },
            ReconnectAttempts = 2
        };
        await using var client = new MqttTopicClient(config, [Route]);
        var error = (await Assert.ThrowsAsync<PlcException>(() => client.ConnectAsync())).Error;
        if (fault is "login" or "subscription")
        {
            Assert.Equal(PlcErrorKind.Device, error.Kind);
            Assert.Equal(135u, error.NativeCode);
            Assert.Equal(1, broker.Connects);
        }
        else
        {
            Assert.Equal(0, broker.Connects);
            Assert.Equal(PlcErrorKind.Configuration, error.Kind);
        }
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        Assert.False(client.IsRecovering);
        Assert.Equal(0, broker.Publications);
    }

    [Fact]
    public async Task Bounded_reconnect_after_network_loss_reestablishes_clean_subscription_once()
    {
        await using var broker = new MqttBroker();
        await broker.StartAsync();
        const string id = "recovery";
        await using var client = new MqttTopicClient(Secure(broker, MqttVersion.V5, id, retries: 2), [Route]);
        await client.ConnectAsync();
        await broker.DisconnectAsync(id);
        await UntilAsync(() => client.Generation == 2 && !client.IsRecovering);
        Assert.False(client.SessionPresent);
        Assert.Equal(2, broker.Connects);
        Assert.Equal(2, broker.Subscriptions);
        Assert.Equal(1, client.Gaps);
        Assert.Equal(MqttPublishOutcome.Acknowledged, (await client.PublishAsync("level", new byte[] { 45 })).Outcome);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        Assert.Equal(45, (await client.Messages.ReadAsync(cts.Token)).Payload.Span[0]);
        await client.DisconnectAsync();
        Assert.False(client.IsRecovering);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("cancel")]
    [InlineData("dispose")]
    public async Task Lost_puback_after_dispatch_is_unknown_and_never_replayed(string action)
    {
        await using var broker = new MqttBroker { HoldPubAck = true };
        await broker.StartAsync();
        await using var client = new MqttTopicClient(Secure(broker, MqttVersion.V5, "missing",
            retries: 2, timeout: action == "timeout" ? 500 : 3000), [Out]);
        await client.ConnectAsync();
        using var token = new CancellationTokenSource();
        var writing = client.PublishAsync("out", new byte[] { 22 }, cancellationToken: token.Token);
        await broker.Publication.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (action == "cancel") await token.CancelAsync();
        if (action == "dispose") await client.DisposeAsync();
        var result = await writing;
        Assert.Equal(MqttPublishOutcome.Unknown, result.Outcome);
        Assert.Equal(action == "timeout" ? PlcErrorKind.Timeout : PlcErrorKind.Cancelled, result.Error?.Kind);
        if (action != "dispose")
        {
            await UntilAsync(() => client.Generation == 2 && !client.IsRecovering);
            Assert.Equal(PlcConnectionState.Communicating, client.State);
        }
        Assert.Equal(1, broker.Publications);
    }

    [Fact]
    public async Task Exact_fixed_header_subscribe_and_qos2_duplicate_until_pubrel()
    {
        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exchange = Script(
            (Connect311, ConnAck311), ("8206 000100017302", "9003000102"),
            ("", "3406 000173 002A 41"),
            ("5002002A", "3C06 000173 002A 41"),
            ("5002002A", "6202002A"),
            ("7002002A", "3406 000173 002A 42"),
            ("5002002A", "6202002A"),
            ("7002002A", ""));
        await using var peer = new TcpPeer(async (stream, ct) =>
        {
            await exchange(stream, ct);
            complete.SetResult();
            await ExpectAsync(stream, "E000", ct);
        });
        await using var client = new MqttTopicClient(Plain(peer), [Route with { Qos = ExactlyOnce }]);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        await client.ConnectAsync(cts.Token);
        var a = await client.Messages.ReadAsync(cts.Token);
        var b = await client.Messages.ReadAsync(cts.Token);
        Assert.Equal(65, a.Payload.Span[0]);
        Assert.Equal(66, b.Payload.Span[0]);
        Assert.Equal(42, a.PacketId);
        Assert.Equal(1, client.SuppressedDuplicates);
        Assert.False(client.Messages.TryRead(out _));
        await complete.Task.WaitAsync(cts.Token);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task Qos1_duplicates_are_flagged_and_unknown_routes_are_ignored()
    {
        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exchange = Script(
            (Connect311, ConnAck311), ("8206 000100017301", "9003000101 300400017841 3206000173002A41"),
            ("4002002A", "3A06000173002A41"),
            ("4002002A", ""));
        await using var peer = new TcpPeer(async (stream, ct) =>
        {
            await exchange(stream, ct);
            complete.SetResult();
            await ExpectAsync(stream, "E000", ct);
        });
        await using var client = new MqttTopicClient(Plain(peer), [Route]);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        await client.ConnectAsync(cts.Token);
        var first = await client.Messages.ReadAsync(cts.Token);
        var second = await client.Messages.ReadAsync(cts.Token);
        Assert.False(first.Duplicate);
        Assert.True(second.Duplicate);
        Assert.Equal(first.PacketId, second.PacketId);
        Assert.Equal(1, client.Ignored);
        Assert.Equal(0, client.SuppressedDuplicates);
        await complete.Task.WaitAsync(cts.Token);
        await client.DisconnectAsync();
    }

    [Theory]
    [InlineData("30 FF 7F", PlcErrorKind.Capacity)]
    [InlineData("30 80 00", PlcErrorKind.Frame)]
    [InlineData("30 80 80 80 80", PlcErrorKind.Frame)]
    public async Task Refuse_oversized_or_invalid_remaining_length_before_body(string header, PlcErrorKind kind)
    {
        await using var peer = new TcpPeer(async (stream, ct) =>
        {
            await ExpectAsync(stream, Connect311, ct);
            await stream.WriteAsync(Hex(ConnAck311), ct);
            await ExpectAsync(stream, "3206000173000101", ct);
            foreach (var b in Hex(header)) await stream.WriteAsync(new byte[] { b }, ct);
            try { await stream.ReadAsync(new byte[1], ct); } catch (IOException) { }
        });
        await using var client = new MqttTopicClient(Plain(peer), [Out]);
        await client.ConnectAsync();
        var publishing = await client.PublishAsync("out", new byte[] { 1 });
        Assert.Equal(MqttPublishOutcome.Unknown, publishing.Outcome);
        Assert.Equal(kind, publishing.Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    [Fact]
    public async Task Mqtt5_negative_pubrec_ends_the_exchange_without_pubrel_or_reconnect()
    {
        await using var peer = new TcpPeer(Script(
            (Connect5, ConnAck5), ("340700017300010041", "500400018700"),
            ("340700017300020042", "50020002"), ("62020002", "70020002"), (Disconnect5, "")));
        await using var client = new MqttTopicClient(Plain5(peer), [Out with { Qos = ExactlyOnce }]);
        await client.ConnectAsync();
        var result = await client.PublishAsync("out", new byte[] { 65 });
        Assert.Equal(MqttPublishOutcome.Rejected, result.Outcome);
        Assert.Equal(135u, result.Error?.NativeCode);
        Assert.Equal((ushort)1, result.PacketId);
        Assert.Equal(MqttPublishOutcome.Acknowledged, (await client.PublishAsync("out", new byte[] { 66 })).Outcome);
        Assert.Equal(1, client.Generation);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task Mqtt5_negative_pubcomp_preserves_lost_identifier_code_and_ambiguous_outcome()
    {
        await using var peer = new TcpPeer(Script((Connect5, ConnAck5), ("340700017300010041", "50020001"),
            ("62020001", "700400019200"), (Disconnect5, "")));
        await using var client = new MqttTopicClient(Plain5(peer), [Out with { Qos = ExactlyOnce }]);
        await client.ConnectAsync();
        var result = await client.PublishAsync("out", new byte[] { 65 });
        Assert.Equal(MqttPublishOutcome.Unknown, result.Outcome);
        Assert.Equal(146u, result.Error?.NativeCode);
        Assert.Equal((byte)146, result.ReasonCode);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task Mqtt5_enforces_maximum_qos_and_packet_size_and_retain_before_sending()
    {
        await using var peer = new TcpPeer(Script((Connect5, "200C 0000 09 2401 2500 2700000020"),
            ("320700017300010041", "400400019700"), (Disconnect5, "")));
        await using var client = new MqttTopicClient(Plain5(peer), [Out, new("other", "o", MqttDirection.Publish, ExactlyOnce)]);
        await client.ConnectAsync();
        Assert.Equal(PlcErrorKind.Unsupported, (await client.PublishAsync("out", default, true)).Error?.Kind);
        Assert.Equal(PlcErrorKind.Unsupported, (await client.PublishAsync("other", default)).Error?.Kind);
        Assert.Equal(PlcErrorKind.Capacity, (await client.PublishAsync("out", new byte[32])).Error?.Kind);
        var result = await client.PublishAsync("out", new byte[] { 65 });
        Assert.Equal(MqttPublishOutcome.Rejected, result.Outcome);
        Assert.Equal(151u, result.Error?.NativeCode);
        await client.DisconnectAsync();
    }

    [Theory]
    [InlineData("40020003")]
    [InlineData("50020001")]
    [InlineData("3206000173000041")]
    [InlineData("380400017341")]
    public async Task Mismatched_packet_id_or_invalid_flag_is_never_an_ack(string response)
    {
        await using var peer = new TcpPeer(Script((Connect311, ConnAck311), ("3206000173000101", response)));
        await using var client = new MqttTopicClient(Plain(peer), [Out]);
        await client.ConnectAsync();
        var result = await client.PublishAsync("out", new byte[] { 1 });
        Assert.Equal(MqttPublishOutcome.Unknown, result.Outcome);
        Assert.Equal(PlcErrorKind.Frame, result.Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    [Fact]
    public async Task Mqtt311_preserves_original_connect_return_code()
    {
        await using var peer = new TcpPeer(Script((Connect311, "20020005")));
        await using var client = new MqttTopicClient(Plain(peer), [Route]);
        var error = await Assert.ThrowsAsync<PlcException>(() => client.ConnectAsync());
        Assert.Equal(PlcErrorKind.Device, error.Error.Kind);
        Assert.Equal(5u, error.Error.NativeCode);
    }

    [Theory]
    [InlineData("80")]
    [InlineData("00")]
    public async Task Rejected_or_downgraded_subscription_does_not_release_early_messages(string status)
    {
        await using var peer = new TcpPeer(Script((Connect311, ConnAck311),
            ("8206000100017301", "300400017341 90030001" + status)));
        await using var client = new MqttTopicClient(Plain(peer), [Route]);
        var failure = await Assert.ThrowsAsync<PlcException>(() => client.ConnectAsync());
        Assert.Equal(PlcErrorKind.Device, failure.Error.Kind);
        Assert.Equal((uint)Hex(status)[0], failure.Error.NativeCode);
        Assert.False(client.Messages.TryRead(out _));
    }

    [Fact]
    public async Task Inbound_qos2_duplicate_after_resume_is_suppressed_until_pubrel()
    {
        const string persistent = "100D00044D5154540400001E000141";
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var peer = new TcpPeer(async (stream, ct) =>
        {
            await Script((persistent, ConnAck311), ("8206000100017302", "9003000102 3406000173002A41"),
                ("5002002A", ""))(stream, ct);
            await first.Task.WaitAsync(ct);
        }, async (stream, ct) =>
        {
            await Script((persistent, "20020100 3C06000173002A41"), ("5002002A", "6202002A"),
                ("7002002A", "3406000173002A42"), ("5002002A", "6202002A"), ("7002002A", ""))(stream, ct);
            complete.SetResult();
            await ExpectAsync(stream, "E000", ct);
        });
        var config = new MqttConfiguration("127.0.0.1", peer.Port, "A", MqttVersion.V311)
            { Tls = null, PersistentSession = true };
        await using var client = new MqttTopicClient(config, [Route with { Qos = ExactlyOnce }]);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        await client.ConnectAsync(cts.Token);
        var a = await client.Messages.ReadAsync(cts.Token);
        first.SetResult();
        await UntilAsync(() => client.Gaps == 1);
        await client.ConnectAsync(cts.Token);
        await complete.Task.WaitAsync(cts.Token);
        var b = await client.Messages.ReadAsync(cts.Token);
        Assert.True(client.SessionPresent);
        Assert.Equal(1, a.Generation);
        Assert.Equal(2, b.Generation);
        Assert.Equal(65, a.Payload.Span[0]);
        Assert.Equal(66, b.Payload.Span[0]);
        Assert.False(client.Messages.TryRead(out _));
        Assert.Equal(1, client.SuppressedDuplicates);
        await client.DisconnectAsync();
    }

    [Theory]
    [InlineData(MqttVersion.V311)]
    [InlineData(MqttVersion.V5)]
    public async Task Lost_outbound_ack_in_persistent_session_requires_deliberate_reset(MqttVersion version)
    {
        await using var broker = new MqttBroker { HoldPubAck = true };
        await broker.StartAsync();
        await using var client = new MqttTopicClient(Secure(broker, version, "pending", resume: true, retries: 2), [Route]);
        await client.ConnectAsync();
        using var cancel = new CancellationTokenSource();
        var send = client.PublishAsync("level", new byte[] { 4 }, cancellationToken: cancel.Token);
        await broker.Publication.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cancel.CancelAsync();
        Assert.Equal(MqttPublishOutcome.Unknown, (await send).Outcome);
        Assert.True(client.SessionResetPending);
        var blocked = await Assert.ThrowsAsync<PlcException>(() => client.ConnectAsync());
        Assert.Equal(PlcErrorKind.Configuration, blocked.Error.Kind);
        Assert.Equal(1, broker.Connects);
        broker.HoldPubAck = false;
        await client.ResetSessionAsync();
        Assert.False(client.SessionPresent);
        Assert.False(client.SessionResetPending);
        Assert.Equal(2, broker.Subscriptions);
        Assert.Equal(version == MqttVersion.V311 ? 3 : 2, broker.Connects);
        Assert.Equal(1, broker.Publications);
        Assert.Equal(MqttPublishOutcome.Acknowledged, (await client.PublishAsync("level", new byte[] { 7 })).Outcome);
        await client.ReconnectAsync();
        Assert.True(client.SessionPresent);
        Assert.Equal(2, broker.Publications);
    }

    [Fact]
    public async Task Reconnect_attempts_are_bounded_and_never_publish_before_ready()
    {
        var close = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var peer = new TcpPeer(async (stream, ct) =>
        {
            await Script((Connect311, ConnAck311))(stream, ct);
            await close.Task.WaitAsync(ct);
        });
        var attempts = 0;
        var services = new PlcSessionServices
        {
            OpenStream = async ct =>
            {
                if (Interlocked.Increment(ref attempts) > 1) throw new IOException("Network unavailable");
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    await socket.ConnectAsync("127.0.0.1", peer.Port, ct);
                    return new NetworkStream(socket, true);
                }
                catch { socket.Dispose(); throw; }
            }
        };
        var config = new MqttConfiguration("127.0.0.1", peer.Port, "A", MqttVersion.V311)
            { Tls = null, ReconnectAttempts = 3, ReconnectDelay = TimeSpan.FromMilliseconds(15) };
        await using var client = new MqttTopicClient(config, [Out], services);
        await client.ConnectAsync();
        close.SetResult();
        await UntilAsync(() => attempts >= 2 && !client.IsRecovering);
        Assert.Equal(4, attempts);
        Assert.Equal(1, client.Generation);
        Assert.Equal(PlcErrorKind.Transport, client.LastError?.Kind);
        Assert.Equal(MqttPublishOutcome.NotSent, (await client.PublishAsync("out", default)).Outcome);
        Assert.Equal(4, attempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task One_deadline_covers_connect_and_subscribe_and_discards_partial_delivery(bool cancel)
    {
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var peer = new TcpPeer(async (stream, ct) =>
        {
            await Script((Connect311, ConnAck311), ("8206000100017301", "300400017341 900300"))(stream, ct);
            received.SetResult();
            try { await stream.ReadAsync(new byte[1], ct); } catch (IOException) { }
        });
        var config = new MqttConfiguration("127.0.0.1", peer.Port, "A", MqttVersion.V311)
            { Tls = null, ConnectTimeout = TimeSpan.FromMilliseconds(cancel ? 5000 : 500) };
        await using var client = new MqttTopicClient(config, [Route]);
        using var cts = new CancellationTokenSource();
        var setup = client.ConnectAsync(cts.Token);
        await received.Task.WaitAsync(TimeSpan.FromSeconds(3));
        if (cancel) await cts.CancelAsync();
        var ex = await Assert.ThrowsAsync<PlcException>(() => setup);
        Assert.Equal(cancel ? PlcErrorKind.Cancelled : PlcErrorKind.Timeout, ex.Error.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        Assert.False(client.Messages.TryRead(out _));
    }

    [Fact]
    public async Task Slow_consumer_receives_latest_bounded_payloads()
    {
        await using var broker = new MqttBroker();
        await broker.StartAsync();
        await using var client = new MqttTopicClient(Secure(broker, MqttVersion.V5, "slow", queue: 2), [Route]);
        await client.ConnectAsync();
        for (byte i = 1; i <= 6; i++)
            Assert.Equal(MqttPublishOutcome.Acknowledged, (await client.PublishAsync("level", new byte[] { i })).Outcome);
        await UntilAsync(() => client.Dropped == 4);
        Assert.True(client.Messages.TryRead(out var first));
        Assert.Equal(5, first.Payload.Span[0]);
        Assert.True(client.Messages.TryRead(out var last));
        Assert.Equal(6, last.Payload.Span[0]);
        Assert.False(client.Messages.TryRead(out _));
    }
}
