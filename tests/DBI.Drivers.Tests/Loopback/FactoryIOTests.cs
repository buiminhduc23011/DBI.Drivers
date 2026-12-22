using System.Net;
using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.FactoryIO;
using Samples;

namespace DBI.Drivers.Tests.Loopback;

public sealed class FactoryIOTests
{
    static readonly PlcTagRequest Input = new("eye", "in", PlcDataType.Bool);
    static readonly PlcTagRequest Output = new("motor", "out", PlcDataType.Bool);
    static readonly PlcTagRequest Speed = new("speed", "speed", PlcDataType.Float32);
    static readonly PlcTagRequest Pieces = new("counter", "pieces", PlcDataType.Int32);

    sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => send(request, ct);
    }

    static HttpResponseMessage Reply(string json, int code = 200) => new((HttpStatusCode)code)
    { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    static FactoryIOClient Client(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send,
        int retries = 0, int timeout = 3000, string catalog = FactoryIOPeer.Catalog) =>
        new(new()
        {
            Connection = new("127.0.0.1", 7410)
            {
                TransactionTimeout = TimeSpan.FromMilliseconds(timeout),
                ReadRetries = retries,
                RetryDelay = TimeSpan.FromMilliseconds(5)
            },
            HandlerFactory = () => new Handler((request, ct) => request.RequestUri!.AbsolutePath == "/api/tags"
                ? Task.FromResult(Reply(catalog)) : send(request, ct))
        });

    [Fact]
    public async Task Http10_loopback_sends_one_get_for_overlapping_tags_and_writes_output_by_id()
    {
        await using var peer = new FactoryIOPeer(4);
        await using var client = new FactoryIOClient(new() { Connection = new("127.0.0.1", peer.Port) });
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        Assert.Equal(PlcErrorKind.Disconnected, (await client.ReadAsync<bool>(Input)).Error?.Kind);
        Assert.Equal(0, peer.Requests);
        await Task.WhenAll(client.ConnectAsync(), client.ConnectAsync());
        Assert.Equal(PlcConnectionState.Communicating, client.State);
        Assert.Equal(2, client.Tags.Count(t => t.Name == "Conveyor"));
        var forced = client.Tags.Single(t => t.Id == "pieces");
        Assert.True(forced.IsForced && forced.OpenCircuit);
        Assert.Equal(42, forced.ForcedValue);
        var bad = Input with { Address = "Conveyor" };
        var read = await client.ReadManyAsync([Input, Output, Input, bad, Output with { DataType = PlcDataType.Int32 }]);
        Assert.Equal(new object?[] { true, false, true, null, null }, read.Results.Select(r => r.Value));
        Assert.Equal(PlcErrorKind.Address, read.Results[3].Error?.Kind);
        Assert.Equal(PlcErrorKind.Conversion, read.Results[4].Error?.Kind);
        Assert.Equal(2, peer.Requests);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(Input, true)).Outcome);
        Assert.True((await client.WriteAsync(Output, true)).IsSuccess);
        Assert.Equal(1, peer.Writes);
        var after = await client.ReadManyAsync([Input, Output]);
        Assert.Equal(true, after.Results[1].GetValueOrThrow());
        Assert.Equal(4, peer.Requests);
        await client.DisconnectAsync();
        Assert.Empty(client.Tags);
    }

    [Fact]
    public async Task Partial_errors_are_keyed_by_id_despite_reordered_response()
    {
        int requests = 0;
        await using var client = Client(async (req, ct) =>
        {
            requests++;
            Assert.Equal("/api/tag/values", req.RequestUri!.AbsolutePath);
            string body = await req.Content!.ReadAsStringAsync(ct);
            if (req.Method == HttpMethod.Get)
            {
                Assert.Equal("""["out","speed","pieces","in"]""", body);
                return Reply("""
                [{"id":"pieces","value":-2147483648},{"id":"speed","value":8.496892},
                 {"id":"out","code":404,"error":"Missing tag"}]
                """);
            }
            Assert.Equal(HttpMethod.Put, req.Method);
            Assert.Equal("""[{"id":"speed","value":-0.25},{"id":"out","value":true},{"id":"pieces","value":2147483647}]""", body);
            return Reply("""[{"id":"out","code":406,"error":"Not allowed."}]""");
        });
        await client.ConnectAsync();
        var read = (await client.ReadManyAsync([Output, Speed, Pieces, Input])).Results;
        Assert.Equal(404u, read[0].Error?.NativeCode);
        Assert.Equal(8.496892f, read[1].GetValueOrThrow());
        Assert.Equal(int.MinValue, read[2].GetValueOrThrow());
        Assert.Equal(PlcErrorKind.Frame, read[3].Error?.Kind);
        var write = await client.WriteManyAsync([new(Speed, -0.25f), new(Input, true), new(Output, true), new(Pieces, int.MaxValue)]);
        Assert.Equal(new[] { PlcWriteOutcome.Confirmed, PlcWriteOutcome.NotSent, PlcWriteOutcome.Rejected, PlcWriteOutcome.Confirmed },
            write.Select(w => w.Outcome));
        Assert.Equal(406u, write[2].Error?.NativeCode);
        Assert.Equal(2, requests);
    }

    [Fact]
    public async Task Invalid_addresses_and_writes_never_reach_http()
    {
        await using var client = Client((_, _) => throw new Xunit.Sdk.XunitException("Unexpected request"));
        await client.ConnectAsync();
        Assert.All(await client.WriteManyAsync([new(Output, true), new(Output, false)]),
            w => Assert.Equal(PlcWriteOutcome.NotSent, w.Outcome));
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(Pieces, (long)1)).Outcome);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(Speed, float.PositiveInfinity)).Outcome);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(Speed, float.NaN)).Outcome);
        Assert.Equal(PlcErrorKind.Address, (await client.ReadAsync<bool>(Input with { Address = "" })).Error?.Kind);
        Assert.Equal(PlcErrorKind.Conversion, (await client.ReadAsync<int>(Input)).Error?.Kind);
        Assert.Equal(PlcErrorKind.Unsupported, (await client.ReadAsync<bool>(Input with { Count = 2 })).Error?.Kind);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(Output, true, stop.Token)).Outcome);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[")]
    [InlineData("[{\"id\":\"in\",\"value\":true}]")]
    [InlineData("[{\"id\":\"out\",\"value\":1}]")]
    [InlineData("[{\"id\":\"out\",\"id\":\"out\",\"value\":true}]")]
    [InlineData("[{\"id\":\"out\",\"value\":true},{\"id\":\"out\",\"value\":false}]")]
    public async Task Wrong_id_type_count_or_malformed_json_cannot_confirm_write_or_return_good(string json)
    {
        int calls = 0;
        await using var client = Client((_, _) => { calls++; return Task.FromResult(Reply(json)); }, retries: 2);
        await client.ConnectAsync();
        Assert.False((await client.ReadAsync<bool>(Output)).IsGood);
        Assert.Equal(PlcWriteOutcome.Unknown, (await client.WriteAsync(Output, true)).Outcome);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Rejects_duplicate_ids_oversized_catalog_and_non_finite_or_overflowing_values()
    {
        await using var dup = Client((_, _) => throw new InvalidOperationException(), catalog:
            FactoryIOPeer.Catalog.Replace("\"id\":\"out\"", "\"id\":\"in\""));
        Assert.Equal(PlcErrorKind.Frame, (await Assert.ThrowsAsync<PlcException>(() => dup.ConnectAsync())).Error.Kind);
        await using var limited = new FactoryIOClient(new()
        {
            MaxBodyBytes = 256, HandlerFactory = () => new Handler((_, _) => Task.FromResult(Reply(FactoryIOPeer.Catalog)))
        });
        Assert.Equal(PlcErrorKind.Frame, (await Assert.ThrowsAsync<PlcException>(() => limited.ConnectAsync())).Error.Kind);
        await using var bad = Client((_, _) => Task.FromResult(Reply(
            """[{"id":"speed","value":1e99},{"id":"pieces","value":2147483648}]""")));
        await bad.ConnectAsync();
        Assert.All((await bad.ReadManyAsync([Speed, Pieces])).Results, r => Assert.Equal(PlcErrorKind.Conversion, r.Error?.Kind));
    }

    [Theory]
    [InlineData("dispose")]
    [InlineData("cancel")]
    [InlineData("timeout")]
    public async Task Lost_ack_is_unknown_and_never_replayed(string action)
    {
        int writes = 0;
        var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var client = Client(async (req, ct) =>
        {
            Assert.Equal(HttpMethod.Put, req.Method);
            Interlocked.Increment(ref writes);
            seen.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        }, retries: 2, timeout: action == "timeout" ? 150 : 5000);
        await client.ConnectAsync();
        using var stop = new CancellationTokenSource();
        var operation = client.WriteAsync(Output, true, stop.Token);
        await seen.Task.WaitAsync(TimeSpan.FromSeconds(2));
        if (action == "cancel") await stop.CancelAsync();
        if (action == "dispose") await client.DisposeAsync();
        var result = await operation.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(PlcWriteOutcome.Unknown, result.Outcome);
        Assert.Equal(action == "timeout" ? PlcErrorKind.Timeout : PlcErrorKind.Cancelled, result.Error?.Kind);
        Assert.Equal(1, writes);
        await client.DisposeAsync();
        Assert.Equal(PlcConnectionState.Disposed, client.State);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.ConnectAsync());
    }

    [Fact]
    public async Task Transient_read_retry_is_limited_and_failure_needs_explicit_reconnect()
    {
        int calls = 0;
        await using var client = Client((_, _) =>
        {
            if (++calls is 1 or 3 or 4) throw new HttpRequestException();
            return Task.FromResult(Reply("""[{"id":"out","value":true}]"""));
        }, retries: 1);
        await client.ConnectAsync();
        Assert.True((await client.ReadAsync<bool>(Output)).GetValueOrThrow());
        Assert.Equal(2, calls);
        Assert.Equal(PlcErrorKind.Transport, (await client.ReadAsync<bool>(Output)).Error?.Kind);
        Assert.Equal(4, calls);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(Output, true)).Outcome);
        await client.ConnectAsync();
        Assert.True((await client.ReadAsync<bool>(Output)).GetValueOrThrow());
        Assert.Equal(5, calls);
    }

    [Theory]
    [InlineData(400, PlcWriteOutcome.Rejected)]
    [InlineData(500, PlcWriteOutcome.Unknown)]
    [InlineData(302, PlcWriteOutcome.Unknown)]
    public async Task Non_ok_response_preserves_http_code(int code, PlcWriteOutcome outcome)
    {
        await using var client = Client((_, _) => Task.FromResult(Reply("", code)));
        await client.ConnectAsync();
        var result = await client.WriteAsync(Output, true);
        Assert.Equal(outcome, result.Outcome);
        Assert.Equal((uint)code, result.Error?.NativeCode);
        Assert.Equal(PlcConnectionState.Communicating, client.State);
    }

    [Fact]
    public async Task Concurrent_operations_are_serialized_and_disconnect_cancels_the_queue()
    {
        int calls = 0;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var client = Client(async (_, ct) =>
        {
            Interlocked.Increment(ref calls);
            ready.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        });
        await client.ConnectAsync();
        var work = Enumerable.Range(0, 6).Select(_ => client.ReadAsync<bool>(Input)).ToArray();
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var write = client.WriteAsync(Output, false);
        await client.DisconnectAsync();
        Assert.All(await Task.WhenAll(work), r => Assert.Equal(PlcErrorKind.Cancelled, r.Error?.Kind));
        Assert.Equal(PlcWriteOutcome.NotSent, (await write).Outcome);
        Assert.Equal(1, calls);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }
}
