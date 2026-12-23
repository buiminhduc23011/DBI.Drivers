using System.Net;
using System.Net.Sockets;
using DBI.Drivers.Bacnet;
using DBI.Drivers.Core;
using Samples.Bacnet;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public sealed class BacnetTests
{
    static readonly BacnetObjectId Ai1 = new(0, 1);
    static readonly BacnetTag Present = new("value", new(Ai1, 85));
    static readonly BacnetTag Status = new("status", new(Ai1, 111));
    static readonly BacnetTag Units = new("units", new(Ai1, 117));
    static readonly BacnetTag Output = new("binary", new(new(4, 1), 85));
    const string Read = "810A0011 0104 0003000C 0C00000001 1955";
    const string Success = "810A0017 0100 30000C 0C00000001 1955 3E444239999A3F";
    const string Write = "810A0017 0104 0003050F 0C01000001 1955 3E91003F 4907";
    const string Subscribe = "810A0015 0104 00030005 0901 1C00000001 2900 393C";
    const string Notification = "810A0021 0100 1002 0901 1C0200002A 2C00000001 393B 4E09552E444239999A2F4F";
    static UdpClient Peer() => new(new IPEndPoint(IPAddress.Loopback, 0));
    static BacnetIpClient Client(UdpClient peer, byte start = 0, int timeoutMs = 2000, int retries = 0,
        int limit = 16, bool multiple = true) => new(new(new("127.0.0.1", ((IPEndPoint)peer.Client.LocalEndPoint!).Port)
        {
            TransactionTimeout = TimeSpan.FromMilliseconds(timeoutMs), ReadRetries = retries, RetryDelay = TimeSpan.FromMilliseconds(1)
        }, 42) { InitialInvokeId = start, MaxPropertiesPerRequest = limit, UseReadPropertyMultiple = multiple },
        new() { TrafficCapacity = 16 });

    static async Task<IPEndPoint> Expect(UdpClient peer, string expected)
    {
        var rx = await peer.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(4));
        Assert.True(IPAddress.IsLoopback(rx.RemoteEndPoint.Address));
        Assert.Equal(Hex(expected), rx.Buffer);
        return rx.RemoteEndPoint;
    }

    static string Response(string apdu)
    {
        var length = 6 + Hex(apdu).Length;
        return $"810A{length:X4} 0100 {apdu}";
    }

    [Fact]
    public async Task Independent_stack_decodes_requests_encodes_replies_and_renews_cov()
    {
        await using var device = new BacnetPeer();
        await using var client = new BacnetIpClient(new(new("127.0.0.1", device.Port), 42) { MaxSubscriptions = 1 });
        await client.ConnectAsync();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(7));
        var ct = stop.Token;
        var obj = new BacnetObjectId(2, 3);
        var name = new BacnetTag("name", new(obj, 77));
        var level = new BacnetTag("level", new(obj, 85));
        var batch = await client.ReadManyAsync([name, level, level], ct);
        Assert.Equal("Loopback", batch.Results[0].GetValueOrThrow().Get<string>());
        Assert.Equal(17.5f, batch.Results[1].GetValueOrThrow().Get<float>());
        Assert.Equal(1, device.MultipleReads);
        var missing = await client.ReadAsync(Present, ct);
        var error = Assert.IsType<BacnetError>(missing.Error);
        Assert.Equal(1u, error.ErrorClass);
        Assert.Equal(31u, error.NativeCode);
        Assert.Equal(PlcConnectionState.Communicating, client.State);
        await using var watch = await client.SubscribeCovAsync(obj, 2, cancellationToken: ct);
        Assert.Equal(17.5f, (await watch.Changes.ReadAsync(ct)).Changes.Single().Value.Get<float>());
        Assert.Equal(PlcErrorKind.Capacity, (await Assert.ThrowsAsync<PlcException>(() =>
            client.SubscribeCovAsync(obj, 2))).Error.Kind);
        Assert.True((await client.WriteAsync(level, new(BacnetType.Real, 9.75f), 16, ct)).IsSuccess);
        Assert.Equal(16, device.LastPriority);
        Assert.Equal(9.75f, (await watch.Changes.ReadAsync(ct)).Changes.Single().Value.Get<float>());
        while (watch.Renewals == 0) await Task.Delay(20, ct);
        Assert.True(device.Subscriptions >= 2);
        await client.DisconnectAsync();
        Assert.True(watch.CancellationConfirmed);
        Assert.Null(watch.LastError);
        Assert.Equal(1, device.Cancellations);
        Assert.Equal(1, device.Writes);
        await client.ConnectAsync(ct);
        Assert.Equal(9.75f, (await client.ReadAsync<float>(level, ct)).GetValueOrThrow());
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("255.255.255.255")]
    [InlineData("224.0.0.2")]
    [InlineData("127.0.0.255")]
    [InlineData("127.1")]
    [InlineData("localhost")]
    [InlineData("::1")]
    public void Reject_nonunicast_or_ambiguous_endpoints(string host) =>
        Assert.Throws<ArgumentException>(() => new BacnetIpClient(new(new(host, 47808), 5)));

    [Fact]
    public async Task No_implicit_io_and_no_unsupported_or_malformed_writes()
    {
        using var peer = Peer();
        await using var client = Client(peer);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        Assert.Equal(PlcErrorKind.Disconnected, (await client.ReadAsync(Present)).Error?.Kind);
        foreach (var property in new BacnetProperty[] { new(new(1024, 1), 85), new(new(1, 4194303), 85),
                     new(Ai1, 8), new(Ai1, 80), new(Ai1, 105), new(Ai1, 4194304) })
            Assert.Equal(PlcErrorKind.Address, (await client.ReadAsync(new("bad", property))).Error?.Kind);
        await client.ConnectAsync();
        Assert.Equal(PlcConnectionState.Open, client.State);
        foreach (byte p in new byte[] { 0, 6, 17, 255 })
            Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(Output, new(BacnetType.Enumerated, 1u), p)).Outcome);
        foreach (var bad in new BacnetValue[] { BacnetValue.Null, new(BacnetType.Unsigned, -1),
                     new(BacnetType.Real, float.NaN), new(BacnetType.Double, double.PositiveInfinity),
                     new(BacnetType.BitString, new BacnetBits([1], 3)), new(BacnetType.CharacterString, new string('x', 350)),
                     new(BacnetType.OctetString, new byte[256]), new(BacnetType.CharacterString, "\uD800") })
            Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(Output, bad)).Outcome);
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = client.SubscribeCovAsync(Ai1, 0); });
        Assert.Equal(0, peer.Available);
        await client.DisposeAsync();
        await client.DisposeAsync();
        Assert.Equal(PlcConnectionState.Disposed, client.State);
        Assert.Equal(PlcErrorKind.Disposed, (await client.ReadAsync(Present)).Error?.Kind);
    }

    [Fact]
    public async Task Read_multiple_sample_status_units_unknown_object_and_duplicate_slots()
    {
        using var peer = Peer();
        await using var client = Client(peer, 2);
        await client.ConnectAsync();
        var group = client.ReadManyAsync([Present, Status, Present with { Id = "same" }, Units, new("bad", new(Ai1, 8))]);
        var remote = await Expect(peer, "810A0017 0104 0003020E 0C00000001 1E0955096F09751F");
        await peer.SendAsync(Hex("810A0026 0100 30020E 0C00000001 1E 29554E444239999A4F 296F4E8204004F 29754E91404F 1F"), remote);
        var items = (await group).Results;
        Assert.Equal(46.4f, items[0].GetValueOrThrow().Get<float>());
        var bits = items[1].GetValueOrThrow().Get<BacnetBits>();
        Assert.Equal(4, bits.BitCount);
        Assert.False(bits.IsSet(0));
        Assert.Equal("same", items[2].Id);
        Assert.Equal(64u, items[3].GetValueOrThrow().Get<uint>());
        Assert.Equal(BacnetType.Enumerated, items[3].Value!.Type);
        Assert.Equal(PlcErrorKind.Address, items[4].Error?.Kind);
        group = client.ReadManyAsync([Present, Units]);
        remote = await Expect(peer, "810A0015 0104 0003030E 0C00000001 1E095509751F");
        await peer.SendAsync(Hex(Response("30030E 0C00000001 1E 29754E91404F 29555E9101911F5F 1F")), remote);
        items = (await group).Results;
        var error = Assert.IsType<BacnetError>(items[0].Error);
        Assert.Equal(1u, error.ErrorClass);
        Assert.Equal(31u, error.Code);
        Assert.True(items[1].IsGood);
        Assert.Equal(0, peer.Available);
    }

    [Fact]
    public async Task Write_property_priority_7_and_release_null()
    {
        using var peer = Peer();
        await using var client = Client(peer, 5);
        await client.ConnectAsync();
        var write = client.WriteAsync(Output, new(BacnetType.Enumerated, 0u), 7);
        var remote = await Expect(peer, Write);
        await peer.SendAsync(Hex("810A0009 0100 20050F"), remote);
        Assert.True((await write).IsSuccess);
        write = client.WriteAsync(Output, BacnetValue.Null, 7);
        remote = await Expect(peer, "810A0016 0104 0003060F 0C01000001 1955 3E003F 4907");
        await peer.SendAsync(Hex(Response("20060F")), remote);
        Assert.True((await write).IsSuccess);
    }

    [Fact]
    public async Task Concurrent_callers_and_invoke_wrap_reject_late_response_and_foreign_port()
    {
        using var peer = Peer();
        using var other = Peer();
        await using var client = Client(peer, 255);
        await client.ConnectAsync();
        var first = client.ReadAsync<float>(Present);
        var second = client.ReadAsync<float>(Present);
        var remote = await Expect(peer, Read.Replace("0003000C", "0003FF0C"));
        await other.SendAsync(Hex(Response("50FF0C9101911F")), remote);
        await peer.SendAsync(Hex(Response("50FE0C9101911F")), remote);
        await peer.SendAsync(Hex(Success.Replace("30000C", "30FF0C")), remote);
        Assert.Equal(46.4f, (await first).GetValueOrThrow());
        var next = await Expect(peer, Read);
        Assert.NotEqual(remote.Port, next.Port);
        await peer.SendAsync(Hex(Response("50000C9101911F")), remote);
        await peer.SendAsync(Hex(Success), next);
        Assert.Equal(46.4f, (await second).GetValueOrThrow());
        var traffic = new List<PlcTraffic>();
        while (client.Traffic!.TryRead(out var record)) traffic.Add(record);
        Assert.Equal(2, traffic.Count(t => t.Direction == TrafficDirection.Transmit));
    }

    [Theory]
    [InlineData("810B0017 0100 30000C 0C00000001 1955 3E444239999A3F")]
    [InlineData("810A0018 0100 30000C 0C00000001 1955 3E444239999A3F")]
    [InlineData("810A0017 0104 30000C 0C00000001 1955 3E444239999A3F")]
    [InlineData("810A0017 0100 30000E 0C00000001 1955 3E444239999A3F")]
    [InlineData("810A0017 0100 30000C 0C00000002 1955 3E444239999A3F")]
    [InlineData("810A0017 0100 30000C 0C00000001 1956 3E444239999A3F")]
    [InlineData("810A0017 0100 30000C 0C00000001 1955 3E444239999A4F")]
    [InlineData("810A000A 0100 30000C 0C")]
    [InlineData("810A0009 0100 20000C")]
    [InlineData("810A000B 0100 50000C9101")]
    [InlineData("810A0007 0100 30")]
    public async Task Bad_route_length_service_id_or_response(string packet)
    {
        using var peer = Peer();
        await using var client = Client(peer);
        await client.ConnectAsync();
        var read = client.ReadAsync(Present);
        await peer.SendAsync(Hex(packet), await Expect(peer, Read));
        Assert.Equal(PlcErrorKind.Frame, (await read).Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    [Theory]
    [InlineData("600009")]
    [InlineData("71000B")]
    [InlineData("710004")]
    public async Task Fallback_for_unsupported_service_or_apdu_too_large(string reply)
    {
        using var peer = Peer();
        await using var client = Client(peer);
        await client.ConnectAsync();
        var group = client.ReadManyAsync([Present, Units]);
        var remote = await Expect(peer, "810A0015 0104 0003000E 0C00000001 1E095509751F");
        await peer.SendAsync(Hex(Response(reply)), remote);
        remote = await Expect(peer, Read.Replace("0003000C", "0003010C"));
        await peer.SendAsync(Hex(Success.Replace("30000C", "30010C")), remote);
        remote = await Expect(peer, "810A0011 0104 0003020C 0C00000001 1975");
        await peer.SendAsync(Hex(Response("30020C 0C00000001 1975 3E91403F")), remote);
        var items = (await group).Results;
        Assert.Equal(46.4f, items[0].GetValueOrThrow().Get<float>());
        Assert.Equal(64u, items[1].GetValueOrThrow().Get<uint>());
    }

    [Fact]
    public async Task Group_different_objects_split_by_limit_and_keep_duplicate_bytes_independent()
    {
        using var peer = Peer();
        await using var client = Client(peer, limit: 2);
        await client.ConnectAsync();
        var group = client.ReadManyAsync([Present, Output, Present, Status]);
        var remote = await Expect(peer, "810A001C 0104 0003000E 0C00000001 1E09551F 0C01000001 1E09551F");
        await peer.SendAsync(Hex(Response("30000E 0C00000001 1E29554E6201024F1F 0C01000001 1E29554E91014F1F")), remote);
        remote = await Expect(peer, "810A0011 0104 0003010C 0C00000001 196F");
        await peer.SendAsync(Hex(Response("30010C 0C00000001 196F 3E8204803F")), remote);
        var items = (await group).Results;
        var first = items[0].GetValueOrThrow().Get<byte[]>();
        Assert.Equal(new byte[] { 1, 2 }, first);
        first[0] = 99;
        Assert.Equal(1u, items[1].GetValueOrThrow().Get<uint>());
        Assert.Equal(1, items[2].GetValueOrThrow().Get<byte[]>()[0]);
        Assert.True(items[3].GetValueOrThrow().Get<BacnetBits>().IsSet(0));
    }

    [Theory]
    [InlineData("30000E 0C00000001 1E29554E91004F1F")]
    [InlineData("30000E 0C00000001 1E29554E91004F29554E91004F1F")]
    [InlineData("30000E 0C00000001 1E29554E91004F29754E91004F")]
    [InlineData("30000E 0C00000001 1E29554E91004F29754E91004F1F 00")]
    [InlineData("30000E 0C00000001 1E29554E91004F29754E91004F1F 0C00000001 1E1F")]
    public async Task Incomplete_duplicate_or_trailing_list_is_a_bad_frame(string apdu)
    {
        using var peer = Peer();
        await using var client = Client(peer);
        await client.ConnectAsync();
        var group = client.ReadManyAsync([Present, Units]);
        await peer.SendAsync(Hex(Response(apdu)), await Expect(peer, "810A0015 0104 0003000E 0C00000001 1E095509751F"));
        Assert.All((await group).Results, r => Assert.Equal(PlcErrorKind.Frame, r.Error?.Kind));
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    [Fact]
    public async Task Property_array_index_not_ignored_and_null_is_not_a_good_scalar()
    {
        using var peer = Peer();
        await using var client = Client(peer);
        await client.ConnectAsync();
        var tag = new BacnetTag("entry", new(Ai1, 87, 3));
        var read = client.ReadAsync<float>(tag);
        await peer.SendAsync(Hex(Response("30000C 0C00000001 19572903 3E003F")),
            await Expect(peer, "810A0013 0104 0003000C 0C00000001 1957 2903"));
        Assert.Equal(PlcErrorKind.Conversion, (await read).Error?.Kind);
        read = client.ReadAsync<float>(tag);
        await peer.SendAsync(Hex(Response("30010C 0C00000001 19572902 3E444239999A3F")),
            await Expect(peer, "810A0013 0104 0003010C 0C00000001 1957 2903"));
        Assert.Equal(PlcErrorKind.Frame, (await read).Error?.Kind);
    }

    [Theory]
    [InlineData("44 7FC00000", PlcErrorKind.Conversion)]
    [InlineData("55 08 7FF0000000000000", PlcErrorKind.Conversion)]
    [InlineData("12", PlcErrorKind.Frame)]
    [InlineData("30", PlcErrorKind.Frame)]
    [InlineData("46", PlcErrorKind.Frame)]
    [InlineData("82 03 07", PlcErrorKind.Frame)]
    [InlineData("81 04", PlcErrorKind.Frame)]
    [InlineData("75 FF FFFFFFFF", PlcErrorKind.Frame)]
    [InlineData("75 05 00 FFFF", PlcErrorKind.Frame)]
    [InlineData("73 00 FFFF", PlcErrorKind.Conversion)]
    [InlineData("A4 01020304", PlcErrorKind.Unsupported)]
    public async Task Invalid_value(string app, PlcErrorKind kind)
    {
        using var peer = Peer();
        await using var client = Client(peer);
        await client.ConnectAsync();
        var read = client.ReadAsync(Present);
        await peer.SendAsync(Hex(Response($"30000C 0C00000001 1955 3E {app} 3F")), await Expect(peer, Read));
        var result = await read;
        Assert.Equal(kind, result.Error?.Kind);
        Assert.False(result.IsGood);
    }

    [Fact]
    public async Task Scalar_types_use_application_tags_signed_widths_and_big_endian()
    {
        using var peer = Peer();
        await using var client = Client(peer);
        await client.ConnectAsync();
        (BacnetValue value, string hex)[] vectors =
        [
            (new(BacnetType.Boolean, true), "11"),
            (new(BacnetType.Boolean, false), "10"),
            (new(BacnetType.Real, -4.5f), "44C0900000"),
            (new(BacnetType.Double, 1.5), "55083FF8000000000000"),
            (new(BacnetType.Enumerated, 300u), "92012C"),
            (new(BacnetType.Signed, -128), "3180"),
            (new(BacnetType.Signed, -129), "32FF7F"),
            (new(BacnetType.Signed, -32769), "33FF7FFF"),
            (new(BacnetType.Signed, int.MinValue), "3480000000"),
            (new(BacnetType.Unsigned, uint.MaxValue), "24FFFFFFFF"),
            (new(BacnetType.Unsigned, 65536u), "23010000"),
            (new(BacnetType.CharacterString, "Tủ"), "75050054E1BBA7"),
            (new(BacnetType.ObjectIdentifier, new BacnetObjectId(8, 42)), "C40200002A")
        ];
        byte id = 0;
        foreach (var (value, app) in vectors)
        {
            var write = client.WriteAsync(Output, value);
            var request = $"0003{id:X2}0F 0C01000001 1955 3E{app}3F";
            var remote = await Expect(peer, $"810A{6 + Hex(request).Length:X4} 0104 " + request);
            await peer.SendAsync(Hex(Response($"20{id:X2}0F")), remote);
            Assert.True((await write).IsSuccess);
            id++;
            var read = client.ReadAsync(Present);
            remote = await Expect(peer, $"810A0011 0104 0003{id:X2}0C 0C00000001 1955");
            await peer.SendAsync(Hex(Response($"30{id:X2}0C 0C00000001 1955 3E{app}3F")), remote);
            Assert.Equal(value, (await read).GetValueOrThrow());
            id++;
        }
    }

    [Theory]
    [InlineData("50050F91029128", PlcWriteOutcome.Rejected, 40u)]
    [InlineData("600504", PlcWriteOutcome.Rejected, 4u)]
    [InlineData("710508", PlcWriteOutcome.Unknown, 8u)]
    public async Task Known_device_error_abort_and_reject_preserve_reason(string apdu, PlcWriteOutcome expected, uint native)
    {
        using var peer = Peer();
        await using var client = Client(peer, 5);
        await client.ConnectAsync();
        var write = client.WriteAsync(Output, new(BacnetType.Enumerated, 0u), 7);
        await peer.SendAsync(Hex(Response(apdu)), await Expect(peer, Write));
        var result = await write;
        Assert.Equal(expected, result.Outcome);
        Assert.Equal(native, Assert.IsType<BacnetError>(result.Error).Code);
        Assert.Equal(PlcConnectionState.Communicating, client.State);
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("cancel")]
    [InlineData("dispose")]
    public async Task Unknown_write_never_replayed_and_disposal_closes_pending_access(string mode)
    {
        using var peer = Peer();
        await using var client = Client(peer, 5, mode == "timeout" ? 350 : 3000, 2);
        await client.ConnectAsync();
        using var stop = new CancellationTokenSource();
        var write = client.WriteAsync(Output, new(BacnetType.Enumerated, 0u), 7, stop.Token);
        await Expect(peer, Write);
        if (mode == "cancel") await stop.CancelAsync();
        if (mode == "dispose") await client.DisposeAsync();
        var result = await write;
        Assert.Equal(PlcWriteOutcome.Unknown, result.Outcome);
        Assert.Equal(mode == "timeout" ? PlcErrorKind.Timeout : PlcErrorKind.Cancelled, result.Error?.Kind);
        Assert.Equal(0, peer.Available);
        if (mode != "dispose")
        {
            await client.ConnectAsync();
            var next = client.ReadAsync<float>(Present);
            await peer.SendAsync(Hex(Success.Replace("30000C", "30060C")), await Expect(peer, Read.Replace("0003000C", "0003060C")));
            Assert.Equal(46.4f, (await next).GetValueOrThrow());
        }
    }

    [Fact]
    public async Task One_bounded_read_retry_uses_new_invoke_id()
    {
        using var peer = Peer();
        await using var client = Client(peer, retries: 1, timeoutMs: 300);
        await client.ConnectAsync();
        var read = client.ReadAsync<float>(Present);
        await Expect(peer, Read);
        await peer.SendAsync(Hex(Success.Replace("30000C", "30010C")), await Expect(peer, Read.Replace("0003000C", "0003010C")));
        Assert.Equal(46.4f, (await read).GetValueOrThrow());
        Assert.Equal(0, peer.Available);
    }

    [Fact]
    public async Task Cov_filters_device_object_process_and_cancels_on_original_port()
    {
        using var peer = Peer();
        await using var client = Client(peer);
        await client.ConnectAsync();
        var registering = client.SubscribeCovAsync(Ai1, 60, 1);
        var address = await Expect(peer, Subscribe);
        await peer.SendAsync(Hex(Notification), address);
        await peer.SendAsync(Hex(Response("200005")), address);
        await using var watch = await registering;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var first = await watch.Changes.ReadAsync(stop.Token);
        Assert.Equal(1u, first.ProcessId);
        Assert.Equal(42u, first.DeviceInstance);
        Assert.Equal(59u, first.SecondsRemaining);
        Assert.Equal(46.4f, first.Changes.Single().Value.Get<float>());
        foreach (var ignored in new[] { Notification.Replace("0901", "0902"), Notification.Replace("2A", "2B"),
                     Notification.Replace("2C00000001", "2C00000002") })
            await peer.SendAsync(Hex(ignored), address);
        await peer.SendAsync(Hex(Notification), address);
        await peer.SendAsync(Hex(Notification.Replace("4239999A", "3F800000")), address);
        while (watch.Dropped == 0) await Task.Delay(10, stop.Token);
        Assert.Equal(1f, (await watch.Changes.ReadAsync(stop.Token)).Changes.Single().Value.Get<float>());
        Assert.Equal(1, watch.Dropped);
        var closing = client.DisposeAsync().AsTask();
        Assert.Equal(address, await Expect(peer, "810A0011 0104 00030105 0901 1C00000001"));
        await peer.SendAsync(Hex(Response("200105")), address);
        await closing;
        await watch.Changes.Completion.WaitAsync(stop.Token);
        Assert.True(watch.CancellationConfirmed);
    }

    [Fact]
    public async Task Cancel_inflight_subscription_releases_possible_server_context()
    {
        using var peer = Peer();
        await using var client = Client(peer);
        await client.ConnectAsync();
        using var ct = new CancellationTokenSource();
        var registering = client.SubscribeCovAsync(Ai1, 60, cancellationToken: ct.Token);
        var address = await Expect(peer, Subscribe);
        await ct.CancelAsync();
        Assert.Equal(address, await Expect(peer, "810A0011 0104 00030105 0901 1C00000001"));
        await peer.SendAsync(Hex(Response("200105")), address);
        Assert.Equal(PlcErrorKind.Cancelled, (await Assert.ThrowsAsync<PlcException>(() => registering)).Error.Kind);
    }

    [Fact]
    public async Task Subscribe_rejection_sends_no_cancel_while_lost_cancellation_ack_is_reported()
    {
        using var peer = Peer();
        await using var client = Client(peer, timeoutMs: 400);
        await client.ConnectAsync();
        var registering = client.SubscribeCovAsync(Ai1, 60);
        var address = await Expect(peer, Subscribe);
        await peer.SendAsync(Hex(Response("600009")), address);
        Assert.Equal(9u, (await Assert.ThrowsAsync<PlcException>(() => registering)).Error.NativeCode);
        Assert.Equal(0, peer.Available);
        registering = client.SubscribeCovAsync(Ai1, 60);
        address = await Expect(peer, Subscribe.Replace("0901", "0902"));
        await peer.SendAsync(Hex(Response("200005")), address);
        await using var watch = await registering;
        var cancel = watch.DisposeAsync().AsTask();
        Assert.Equal(address, await Expect(peer, "810A0011 0104 00030105 0902 1C00000001"));
        await cancel.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(watch.CancellationConfirmed);
        Assert.Equal(PlcErrorKind.Timeout, watch.LastError?.Kind);
        Assert.Equal(0, peer.Available);
    }

    [Fact]
    public async Task Lost_renewal_ends_subscription_and_releases_lease()
    {
        using var peer = Peer();
        await using var client = Client(peer, timeoutMs: 450);
        await client.ConnectAsync();
        var registering = client.SubscribeCovAsync(Ai1, 1);
        var address = await Expect(peer, Subscribe.Replace("393C", "3901"));
        await peer.SendAsync(Hex(Response("200005")), address);
        await using var watch = await registering;
        Assert.Equal(address, await Expect(peer, "810A0015 0104 00030105 0901 1C00000001 2900 3901"));
        Assert.Equal(address, await Expect(peer, "810A0011 0104 00030205 0901 1C00000001"));
        await peer.SendAsync(Hex(Response("200205")), address);
        await watch.Changes.Completion.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(PlcErrorKind.Timeout, watch.LastError?.Kind);
        Assert.Equal(0, watch.Renewals);
        Assert.True(watch.CancellationConfirmed);
    }
}
