using DBI.Drivers.Core;
using DBI.Drivers.McProtocol;
using DBI.Drivers.Mitsubishi;
using Samples;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public class Fx5uTests
{
    [Fact]
    public async Task Shutdown_when_peer_closes_and_accept_resumes_releases_the_listener()
    {
        for (int i = 0; i < 32; i++)
        {
            await using var sim = new Fx5uSimulator();
            await using var client = new MitsubishiClient(new(new("127.0.0.1", sim.Port)));
            await client.ConnectAsync();
            Assert.Equal((ushort)6549, (await client.ReadAsync<ushort>(new("a", "D100", PlcDataType.UInt16))).GetValueOrThrow());
        }
    }

    [Fact]
    public async Task Batch_keeps_order_duplicates_overlap_and_holes_and_maps_device_error()
    {
        await using var sim = new Fx5uSimulator();
        await using var client = new MitsubishiClient(new(new("127.0.0.1", sim.Port)));
        await client.ConnectAsync();
        var result = await client.ReadManyAsync([
            new("dup", "D101", PlcDataType.Int16),
            new("bad", "D8000", PlcDataType.Int16),
            new("combined", "D100", PlcDataType.UInt32),
            new("dup", "D101", PlcDataType.Int16),
            new("not-implemented-in-peer", "W0", PlcDataType.UInt16),
            new("relay", "M100", PlcDataType.Bool),
            new("gap", "D110", PlcDataType.Int16),
            new("real", "D102", PlcDataType.Float32)
        ]);
        Assert.False(result.IsGood);
        Assert.Equal(new[] { "dup", "bad", "combined", "dup", "not-implemented-in-peer", "relay", "gap", "real" }, result.Results.Select(r => r.Id));
        Assert.Equal((short)4610, result.Results[0].Value);
        Assert.Null(result.Results[1].Value);
        Assert.Equal(PlcErrorKind.Address, result.Results[1].Error?.Kind);
        Assert.Equal(0x12021995u, result.Results[2].Value);
        Assert.Equal((short)4610, result.Results[3].Value);
        Assert.Equal(0xc051u, result.Results[4].Error?.NativeCode);
        Assert.Equal(true, result.Results[5].Value);
        Assert.Equal((short)0, result.Results[6].Value);
        Assert.Equal(0.75f, result.Results[7].Value);
        Assert.Equal(4, sim.Requests.Count);
        Assert.Equal(Hex("500000FFFF0300 0C00 0000 01040000 640000A8 0400"), sim.Requests.First());
    }

    [Fact]
    public async Task Split_reads_reconstruct_arrays_and_overlapping_scalars_but_writes_are_never_split()
    {
        await using var sim = new Fx5uSimulator();
        await using var client = new MitsubishiClient(new(new("127.0.0.1", sim.Port)) { Limits = new(2, 3) });
        await client.ConnectAsync();
        var tag = new PlcTagRequest("arr", "D99", PlcDataType.UInt16, 5);
        var result = await client.ReadManyAsync([tag, new("cross", "D100", PlcDataType.UInt32)]);
        Assert.Equal(new ushort[] { 0, 6549, 4610, 0, 0x3f40 }, result.Results[0].Value);
        Assert.Equal(0x12021995u, result.Results[1].Value);
        Assert.Equal(3, sim.Requests.Count);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(tag, new ushort[5])).Outcome);
        Assert.Equal(3, sim.Requests.Count);
        Assert.True((await client.WriteAsync(new("cross", "D100", PlcDataType.Int32), -123456)).IsSuccess);
        Assert.Equal(-123456, (await client.ReadAsync<int>(new("cross", "D100", PlcDataType.Int32))).GetValueOrThrow());
        var bits = new PlcTagRequest("bits", "M100", PlcDataType.Bool, 3);
        Assert.True((await client.WriteAsync(bits, new[] { true, false, true })).IsSuccess);
        Assert.Equal(new[] { true, false, true }, (await client.ReadAsync<bool[]>(bits)).GetValueOrThrow());
        Assert.Equal(7, sim.Requests.Count);
    }

    [Fact]
    public async Task Bit_and_word_access_to_same_device_use_different_stride_and_alignment()
    {
        await using var sim = new Fx5uSimulator();
        await using var client = new MitsubishiClient(new(new("127.0.0.1", sim.Port)));
        await client.ConnectAsync();
        var result = await client.ReadManyAsync([
            new("word", "M100", PlcDataType.UInt16),
            new("next", "M116", PlcDataType.UInt16),
            new("overlap", "M99", PlcDataType.UInt16),
            new("bit", "M100", PlcDataType.Bool)
        ]);
        Assert.Equal(new object[] { (ushort)1, (ushort)0, (ushort)2, true }, result.Results.Select(r => r.GetValueOrThrow()));
        Assert.Equal(3, sim.Requests.Count);
        Assert.Equal(Hex("01040000 64000090 0200"), sim.Requests.First()[11..]);
        Assert.Equal(Hex("01040100 64000090 0100"), sim.Requests.Last()[11..]);
    }

    [Theory]
    [InlineData("X10", "1000009C", true)]
    [InlineData("y3ff", "FF03009D", true)]
    [InlineData("M32767", "FF7F0090", true)]
    [InlineData("L0010", "0A000092", true)]
    [InlineData("B7fff", "FF7F00A0", true)]
    [InlineData("W10", "100000B4", false)]
    [InlineData("R32767", "FF7F00AF", false)]
    [InlineData("D7999", "3F1F00A8", false)]
    public async Task Binary_profile_radices_and_device_codes(string address, string device, bool bit)
    {
        string request = "500000FFFF0300 0C00 0000 0104 " + (bit ? "0100 " : "0000 ") + device + " 0100";
        await using var peer = new TcpPeer(Script((request, "D00000FFFF0300 " + (bit ? "0300000010" : "040000000100"))));
        await using var client = new MitsubishiClient(new(new("127.0.0.1", peer.Port)));
        await client.ConnectAsync();
        Assert.True((await client.ReadAsync<object>(new("x", address, bit ? PlcDataType.Bool : PlcDataType.UInt16))).IsGood);
    }

    [Theory]
    [InlineData("X400", PlcDataType.Bool)]
    [InlineData("Y-1", PlcDataType.Bool)]
    [InlineData("D7999", PlcDataType.Int32)]
    [InlineData("R32768", PlcDataType.Int16)]
    [InlineData("ZR0", PlcDataType.Int16)]
    [InlineData("M32753", PlcDataType.UInt16)]
    [InlineData("W8000", PlcDataType.Int16)]
    [InlineData("D0.0", PlcDataType.Bool)]
    [InlineData("D0", PlcDataType.Bool)]
    [InlineData("D1A", PlcDataType.UInt16)]
    [InlineData("D١", PlcDataType.UInt16)]
    [InlineData("D999999999999999", PlcDataType.UInt16)]
    [InlineData("B8000", PlcDataType.Bool)]
    [InlineData("L32768", PlcDataType.Bool)]
    public async Task Invalid_span_and_radix_rejected_locally(string address, PlcDataType type)
    {
        await using var client = new MitsubishiClient(new(new("127.0.0.1", 1)));
        var result = await client.ReadAsync<object>(new("bad", address, type));
        Assert.True(result.Error?.Kind is PlcErrorKind.Address or PlcErrorKind.Unsupported);
    }

    [Fact]
    public async Task Cpu_limit_is_not_the_E71_limit_and_input_is_read_only()
    {
        await using var sim = new Fx5uSimulator();
        var options = new MitsubishiOptions(new("127.0.0.1", sim.Port));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MitsubishiClient(options with { Limits = new(960, 7168) }));
        await using var client = new MitsubishiClient(options with { DeviceSizes = new Dictionary<string, int> { ["D"] = 104, ["W"] = 0 } });
        await client.ConnectAsync();
        var tooMany = new PlcTagRequest("b", "M0", PlcDataType.Bool, 3585);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(tooMany, new bool[3585])).Outcome);
        Assert.Equal(PlcWriteOutcome.NotSent, (await client.WriteAsync(new("x", "X10", PlcDataType.Bool), true)).Outcome);
        Assert.Equal(PlcErrorKind.Address, (await client.ReadAsync<int>(new("d", "D103", PlcDataType.Int32))).Error?.Kind);
        Assert.Equal(PlcErrorKind.Address, (await client.ReadAsync<int>(new("w", "W0", PlcDataType.Int32))).Error?.Kind);
        Assert.Empty(sim.Requests);
        Assert.True((await client.WriteAsync(tooMany with { Count = 3584 }, new bool[3584])).IsSuccess);
        Assert.Equal(3585, (await client.ReadAsync<bool[]>(tooMany)).GetValueOrThrow().Length);
        Assert.Equal(3, sim.Requests.Count);
        var rejected = await client.WriteAsync(new("r", "R10", PlcDataType.UInt16), (ushort)1);
        Assert.Equal(PlcWriteOutcome.Rejected, rejected.Outcome);
        Assert.Equal(0xc051u, rejected.Error?.NativeCode);
    }

    [Fact]
    public async Task Slow_trickle_does_not_reset_transaction_deadline()
    {
        await using var peer = new TcpPeer(async (s, ct) =>
        {
            await ExpectAsync(s, "500000FFFF0300 0C00 0000 01040000 640000A8 0100", ct);
            foreach (byte b in Hex("D00000FFFF0300 04000000 9519"))
            {
                try { await s.WriteAsync(new byte[] { b }, ct); }
                catch (IOException) { break; }
                await Task.Delay(55, ct);
            }
        });
        await using var client = new MitsubishiClient(new(new("127.0.0.1", peer.Port) { TransactionTimeout = TimeSpan.FromMilliseconds(250) }));
        await client.ConnectAsync();
        var result = await client.ReadAsync<ushort>(new("x", "D100", PlcDataType.UInt16));
        Assert.Equal(PlcErrorKind.Timeout, result.Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }
}
