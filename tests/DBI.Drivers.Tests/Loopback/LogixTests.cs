using DBI.Drivers.AllenBradley;
using DBI.Drivers.Core;
using static DBI.Drivers.Tests.Loopback.CipPeer;

namespace DBI.Drivers.Tests.Loopback;

public class LogixTests
{
    const string Total = "4C06 910A 546F74616C436F756E74 0100";
    const string TotalReply = "CC000000 C400 16020000";
    const string Carton = "4D06 910A 436172746F6E53697A65 C400 0100 0E000000";
    const string Multi = "0A02 20022401 0200 0600 1200 4C04 9105706172747300 0100 4C07 910B436F6E74726F6C576F726400 0100";
    const string MultiReply = "8A000000 0200 0600 1000 CC000000 C400 2A000000 CC000000 C400 DC010000";
    static readonly PlcTagRequest Count = new("count", "TotalCount", PlcDataType.Int32);
    static readonly PlcTagRequest Size = new("size", "CartonSize", PlcDataType.Int32);
    static LogixClient Client(int port, int max = 500, bool program = false, int timeout = 3000,
        int retries = 0, int pending = 32) =>
        new(new(new("127.0.0.1", port)
        {
            TransactionTimeout = TimeSpan.FromMilliseconds(timeout), ReadRetries = retries,
            RetryDelay = TimeSpan.FromMilliseconds(1), MaxPending = pending
        }, LogixController.CompactLogix5069)
        {
            MaxCipBytes = max, EnableProgramTags = program, StringHandles = new Dictionary<string, ushort> { ["Note"] = 0x3210 }
        }, new() { TrafficCapacity = 128 });

    [Fact]
    public async Task Direct_compactlogix_matches_pm020d_read_write_and_service_packet_examples()
    {
        await using var peer = new TcpPeer(Conversation(async p =>
        {
            await p.ExchangeAsync(Total, TotalReply);
            await p.ExchangeAsync(Carton, "CD000000");
            await p.ExchangeAsync(Multi, MultiReply);
            await p.ExchangeAsync(Multi, "8A001E00 0200 0600 1000 CC000000 C400 2A000000 CC00FF01 0521");
            await p.ExchangeAsync(Carton, "CD00FF01 0721");
            await p.ExchangeAsync(Total, TotalReply);
        }));
        await using var client = Client(peer.Port);
        await client.ConnectAsync();
        Assert.Equal(534, (await client.ReadAsync<int>(Count)).GetValueOrThrow());
        Assert.True((await client.WriteAsync(Size, 14)).IsSuccess);
        var a = new PlcTagRequest("a", "parts", PlcDataType.Int32);
        var b = new PlcTagRequest("b", "ControlWord", PlcDataType.Int32);
        var batch = await client.ReadManyAsync([a, b, a with { Id = "same" }]);
        Assert.Equal(new[] { "a", "b", "same" }, batch.Results.Select(r => r.Id));
        Assert.Equal(new object[] { 42, 476, 42 }, batch.Results.Select(r => r.Value));
        var mixed = await client.ReadManyAsync([a, b, a with { Address = "?" }, b]);
        Assert.Equal(42, mixed.Results[0].Value);
        Assert.Equal(0xffu, mixed.Results[1].Error?.NativeCode);
        Assert.Contains("2105", mixed.Results[1].Error!.Message);
        Assert.Equal(PlcErrorKind.Address, mixed.Results[2].Error?.Kind);
        Assert.Equal(PlcQuality.Bad, mixed.Results[3].Quality);
        var rejected = await client.WriteAsync(Size, 14);
        Assert.Equal(PlcWriteOutcome.Rejected, rejected.Outcome);
        Assert.Contains("2107", rejected.Error!.Message);
        Assert.Equal(534, (await client.ReadAsync<int>(Count)).GetValueOrThrow());
    }

    [Fact]
    public async Task A_1756_controller_uses_backplane_and_program_path_is_opt_in()
    {
        await using var peer = new TcpPeer(Conversation(async p =>
        {
            await p.ExchangeAsync("5202 20062401 0A0C 1000 " + Total + " 0100 0103", TotalReply);
            await p.ExchangeAsync("5202 20062401 0A0C 1600 " + Carton + " 0100 0103", "CD000000");
            await p.ExchangeAsync("5202 20062401 0A0C 1800 4C0A 9109 50726F6772616D3A5000 91014100 29002C01 0200 0100 0103",
                "CC000000 CA00 0000C03F 000020C0");
        }));
        await using var client = new LogixClient(new(new("127.0.0.1", peer.Port), LogixController.ControlLogix1756)
        { BackplaneSlot = 3, EnableProgramTags = true });
        await client.ConnectAsync();
        Assert.Equal(534, (await client.ReadAsync<int>(Count)).GetValueOrThrow());
        Assert.True((await client.WriteAsync(Size, 14)).IsSuccess);
        var array = new PlcTagRequest("n", "Program:P.A[300]", PlcDataType.Float32, 2);
        Assert.Equal(new[] { 1.5f, -2.5f }, (await client.ReadAsync<float[]>(array)).GetValueOrThrow());
    }

    [Fact]
    public async Task Scalar_bool_lint_int_and_known_string_template_use_strict_sizes()
    {
        string field = "03000000 414243" + new string('0', 162);
        await using var peer = new TcpPeer(Conversation(async p =>
        {
            await p.ExchangeAsync("4C02 91014200 0100", "CC000000 C100 FF");
            await p.ExchangeAsync("4D02 91014200 C100 0100 00", "CD000000");
            await p.ExchangeAsync("4C02 91014C00 0100", "CC000000 C500 FFFFFFFFFFFFFF7F");
            await p.ExchangeAsync("4D02 91014900 C300 0100 0080", "CD000000");
            await p.ExchangeAsync("4D03 91044E6F7465 A0021032 0100 " + field, "CD000000");
            await p.ExchangeAsync("4C03 91044E6F7465 0100", "CC000000 A0021032 " + field);
            await p.ExchangeAsync("4C03 91044E6F7465 0100", "CC000000 A0021132 " + field);
            await p.ExchangeAsync("4C03 91044E6F7465 0100", "CC000000 A0021032 53000000" + new string('0', 168));
            await p.ExchangeAsync("4C02 91014600 0100", "CC000000 CA00 0000807F");
        }));
        await using var client = Client(peer.Port);
        await client.ConnectAsync();
        var flag = new PlcTagRequest("b", "B", PlcDataType.Bool);
        Assert.True((await client.ReadAsync<bool>(flag)).GetValueOrThrow());
        Assert.True((await client.WriteAsync(flag, false)).IsSuccess);
        Assert.Equal(long.MaxValue, (await client.ReadAsync<long>(new("l", "L", PlcDataType.Int64))).GetValueOrThrow());
        Assert.True((await client.WriteAsync(new("i", "I", PlcDataType.Int16), short.MinValue)).IsSuccess);
        var note = new PlcTagRequest("n", "Note", PlcDataType.String);
        Assert.True((await client.WriteAsync(note, "ABC")).IsSuccess);
        Assert.Equal("ABC", (await client.ReadAsync<string>(note)).GetValueOrThrow());
        Assert.Equal(PlcErrorKind.Conversion, (await client.ReadAsync<string>(note)).Error?.Kind);
        Assert.Equal(PlcErrorKind.Conversion, (await client.ReadAsync<string>(note)).Error?.Kind);
        Assert.Equal(PlcErrorKind.Conversion, (await client.ReadAsync<float>(new("f", "F", PlcDataType.Float32))).Error?.Kind);
        Assert.Equal(PlcConnectionState.Communicating, client.State);
    }

    [Theory]
    [InlineData("T.")]
    [InlineData("A[-1]")]
    [InlineData("A[1,2,3,4]")]
    [InlineData("A[2147483648]")]
    [InlineData("A[1][0]")]
    [InlineData("A[0,]")]
    [InlineData("Program:Main")]
    [InlineData("9A")]
    [InlineData("TAG.1")]
    [InlineData("Bad__Tag")]
    [InlineData("Alarm ")]
    [InlineData("Tag.A:1")]
    [InlineData("012345678901234567890123456789012345678901")]
    public void Rejects_ambiguous_array_and_scope_notation(string address) =>
        Assert.Throws<PlcException>(() => LogixAddress.Parse(address, true));

    [Fact]
    public async Task Local_limits_and_types_do_not_start_a_connection()
    {
        await using var peer = new TcpPeer();
        var conn = new PlcConnectionOptions("127.0.0.1", peer.Port);
        Assert.Throws<ArgumentException>(() => new LogixClient(new(conn, LogixController.ControlLogix1756)));
        Assert.Throws<ArgumentException>(() => new LogixClient(new(conn, LogixController.CompactLogix5069) { BackplaneSlot = 2 }));
        Assert.Equal(TcpPeer.Hex("91014100 2801 29002C01 2A0000000100 91014200"),
            LogixAddress.Parse("A[1,300,65536].B").ToArray());
        await using var client = Client(peer.Port);
        Assert.Equal(PlcErrorKind.Disconnected, (await client.ReadAsync<int>(Count)).Error?.Kind);
        Assert.Equal(PlcErrorKind.Unsupported, (await client.ReadAsync<int>(Count with { Address = "Program:P.N" })).Error?.Kind);
        Assert.Equal(PlcErrorKind.Unsupported, (await client.ReadAsync<bool[]>(new("b", "B", PlcDataType.Bool, 32))).Error?.Kind);
        Assert.Equal(PlcErrorKind.Conversion, (await client.ReadAsync<float>(Count)).Error?.Kind);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(Size, 14u)).Outcome);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(new("n", "Note", PlcDataType.String), new string('a', 83))).Outcome);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(new("n", "Other", PlcDataType.String), "A")).Outcome);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(new("r", "R", PlcDataType.Float32), float.NaN)).Outcome);
        await Assert.ThrowsAsync<PlcException>(() => client.ReadManyAsync(Enumerable.Repeat(Count, 1025).ToArray()));
        await client.DisposeAsync();
        await client.DisposeAsync();
        Assert.Equal(PlcErrorKind.Disposed, (await client.ReadAsync<int>(Count)).Error?.Kind);
        Assert.False(peer.Pending);
    }

    [Fact]
    public async Task Partial_read_keeps_total_count_and_updates_byte_offset_for_DINT()
    {
        await using var peer = new TcpPeer(Conversation(async p =>
        {
            await p.ExchangeAsync("4C03 91014100 2801 0300", "CC000600 C400 01000000 02000000");
            await p.ExchangeAsync("5203 91014100 2801 0300 08000000", "D2000000 C400 03000000");
        }));
        await using var client = Client(peer.Port);
        await client.ConnectAsync();
        var request = new PlcTagRequest("x", "A[1]", PlcDataType.Int32, 3);
        var batch = await client.ReadManyAsync([request, request with { Id = "y" }]);
        var first = Assert.IsType<int[]>(batch.Results[0].Value);
        Assert.Equal(new[] { 1, 2, 3 }, first);
        first[0] = 9;
        Assert.Equal(new[] { 1, 2, 3 }, Assert.IsType<int[]>(batch.Results[1].Value));
    }

    [Fact]
    public async Task Pm020d_fragmented_SINT_example_uses_offsets_490_980_1470()
    {
        await using var peer = new TcpPeer(Conversation(async p =>
        {
            const string start = "5206 910A 546F74616C436F756E74 D606 ";
            await p.ExchangeAsync(start + "00000000", "D2000600 C200 " + new string('1', 980));
            await p.ExchangeAsync(start + "EA010000", "D2000600 C200 " + new string('2', 980));
            await p.ExchangeAsync(start + "D4030000", "D2000600 C200 " + new string('3', 980));
            await p.ExchangeAsync(start + "BE050000", "D2000000 C200 " + new string('4', 560));
        }));
        await using var client = Client(peer.Port);
        await client.ConnectAsync();
        var result = (await client.ReadAsync<byte[]>(new("t", "TotalCount", PlcDataType.Bytes, 1750))).GetValueOrThrow();
        Assert.Equal(1750, result.Length);
        Assert.Equal(new byte[] { 0x11, 0x22, 0x33, 0x44 }, new[] { result[489], result[490], result[980], result[1470] });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Fragmented_writes_are_opt_in_and_never_replay_a_confirmed_prefix(int failure)
    {
        const string start = "5302 91014100 C400 0F00 ";
        await using var peer = new TcpPeer(Conversation(async p =>
        {
            await p.ExchangeAsync(start + "00000000 " + new string('0', 96), "D3000000");
            string last = start + "30000000 " + new string('0', 24);
            if (failure == 2) await p.ExpectAsync(last);
            else await p.ExchangeAsync(last, failure == 1 ? "D300FF01 0521" : "D3000000");
        }, failure != 2));
        await using var client = Client(peer.Port, max: 64, retries: 2);
        await client.ConnectAsync();
        var request = new PlcTagRequest("a", "A", PlcDataType.Int32, 15);
        var data = new int[15];
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(request, data)).Outcome);
        var result = await client.WriteFragmentedAsync(request, data);
        Assert.Equal(60, result.TotalBytes);
        Assert.Equal(failure == 0 ? 60 : 48, result.ConfirmedBytes);
        Assert.Equal(failure == 0 ? PlcWriteOutcome.Confirmed : PlcWriteOutcome.Unknown, result.Result.Outcome);
        if (failure == 1) Assert.Equal(0xffu, result.Result.Error?.NativeCode);
        Assert.False(peer.Pending);
    }

    [Theory]
    [InlineData("8A000000 0200 0600 0600 CC000000 C400 2A000000 CC000000 C400 DC010000")]
    [InlineData("8A000000 0300 0600 1000 CC000000 C400 2A000000 CC000000 C400 DC010000")]
    [InlineData("8A001E00 0200 0600 1000 CC000000 C400 2A000000 CC000000 C400 DC010000")]
    [InlineData("8A000000 0200 0600 1000 CC000000 C400 2A000000 CD000000 C400 DC010000")]
    public async Task Bad_embedded_offsets_or_status_do_not_leak_partial_results(string bad)
    {
        await using var peer = new TcpPeer(Conversation(p => p.ExchangeAsync(Multi, bad), false));
        await using var client = Client(peer.Port);
        await client.ConnectAsync();
        var batch = await client.ReadManyAsync([Count with { Address = "parts" }, Count with { Address = "ControlWord" }]);
        Assert.All(batch.Results, result => Assert.Equal(PlcErrorKind.Frame, result.Error?.Kind));
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }

    [Fact]
    public async Task Explicit_write_timeout_is_unknown_and_read_retries_renegotiate()
    {
        await using var peer = new TcpPeer(async (s, ct) =>
        {
            var p = new CipPeer(s, ct);
            await p.StartAsync();
            await p.ExpectAsync(Carton);
            Assert.Equal(0, await s.ReadAsync(new byte[1], ct));
        }, Conversation(p => p.ExpectAsync(Total), false, 3),
            Conversation(p => p.ExchangeAsync(Total, TotalReply), true, 5));
        await using var client = Client(peer.Port, retries: 2, timeout: 250);
        await client.ConnectAsync();
        var write = await client.WriteAsync(Size, 14);
        Assert.Equal(PlcWriteOutcome.Unknown, write.Outcome);
        Assert.Equal(PlcErrorKind.Timeout, write.Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        await client.ConnectAsync();
        Assert.Equal(534, (await client.ReadAsync<int>(Count)).GetValueOrThrow());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancelling_or_disposing_during_a_write_does_not_run_queued_reads(bool cancel)
    {
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var peer = new TcpPeer(async (s, ct) =>
        {
            var p = new CipPeer(s, ct);
            await p.StartAsync();
            await p.ExpectAsync(Carton);
            sent.SetResult();
            Assert.Equal(0, await s.ReadAsync(new byte[1], ct));
        });
        await using var client = Client(peer.Port, pending: 2);
        await client.ConnectAsync();
        using var abort = new CancellationTokenSource();
        var write = client.WriteAsync(Size, 14, abort.Token);
        await sent.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var read = client.ReadAsync<int>(Count);
        Assert.Equal(PlcErrorKind.Capacity, (await client.ReadAsync<int>(Count)).Error?.Kind);
        if (cancel) await abort.CancelAsync();
        else await client.DisposeAsync();
        var result = await write;
        Assert.Equal(PlcErrorKind.Cancelled, result.Error?.Kind);
        Assert.Equal(PlcWriteOutcome.Unknown, result.Outcome);
        Assert.False((await read).IsGood);
    }

    [Fact]
    public async Task Batch_split_accounts_for_reply_size_and_never_reads_a_gap()
    {
        const string a = "4C03 91014100 2800 0800";
        const string b = "4C03 91014100 2809 0800";
        await using var peer = new TcpPeer(Conversation(async p =>
        {
            await p.ExchangeAsync(a, "CC000000 C400 " + new string('1', 64));
            await p.ExchangeAsync(b, "CC000000 C400 " + new string('2', 64));
        }));
        await using var client = Client(peer.Port, max: 64);
        await client.ConnectAsync();
        var batch = await client.ReadManyAsync([new("a", "A[0]", PlcDataType.Int32, 8),
            new("b", "A[9]", PlcDataType.Int32, 8)]);
        Assert.True(batch.IsGood);
        Assert.All(Assert.IsType<int[]>(batch.Results[1].Value), n => Assert.Equal(0x22222222, n));
        int tx = 0;
        while (client.Traffic!.TryRead(out var e)) if (e.Direction == TrafficDirection.Transmit) tx++;
        Assert.Equal(3, tx); // RegisterSession and two reads.
    }

    [Theory]
    [InlineData("CC000000 C400 00")]
    [InlineData("CC000600 C400")]
    [InlineData("CC000600 C400 16020000")]
    public async Task Non_progressing_or_inconsistent_transfer_is_a_frame_error(string response)
    {
        await using var peer = new TcpPeer(Conversation(p => p.ExchangeAsync(Total, response), false));
        await using var client = Client(peer.Port);
        await client.ConnectAsync();
        var read = await client.ReadAsync<int>(Count);
        Assert.Equal(PlcErrorKind.Frame, read.Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }
}
