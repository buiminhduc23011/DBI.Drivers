using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.Keyence;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public class KeyenceTests
{
    static string Bytes(string s) => Convert.ToHexString(Encoding.ASCII.GetBytes(s));

    [Theory]
    [InlineData(KeyenceModel.Kv3000Le20V, "MR99915", "MR100000", "CR4000")]
    [InlineData(KeyenceModel.Kv5000BuiltIn, "R99915", "R100000", "CR4000")]
    [InlineData(KeyenceModel.Kv7500BuiltIn, "MR399915", "R100000", "CR8000")]
    [InlineData(KeyenceModel.Kv8000BuiltIn, "R199915", "R200000", "CR8000")]
    public async Task Model_range_and_independent_Host_Link_vectors(KeyenceModel model, string last, string bad, string control)
    {
        await using var peer = new TcpPeer(Script(
            (Bytes($"RD {last}\r"), Bytes("1\r\n")),
            (Bytes("RDS R100 4\r"), Bytes("1 0 1 0\r\n")),
            (Bytes("RDS MR115 2\r"), Bytes("0 1\r\n")),
            (Bytes("WRS MR115 2 1 0\r"), Bytes("OK\r\n")),
            (Bytes("RDS DM200.U 3\r"), Bytes("65535 00002 00042\r\n")),
            (Bytes("WRS EM10.U 2 00001 65535\r"), Bytes("OK\r\n")),
            (Bytes("WR FM32767.U 00003\r"), Bytes("E1\r\n"))));
        await using var client = new KeyenceHostLinkClient(model, new("127.0.0.1", peer.Port));
        await client.ConnectAsync();
        Assert.True((await client.ReadAsync<bool>(new("r", last, PlcDataType.Bool))).GetValueOrThrow());
        foreach (string address in new[] { bad, control, "MR16", "MR1.16", "MR000116", "MR1.", "MR.0", "MR-1", "LR100000", "R1234" })
            Assert.Equal(PlcErrorKind.Address, (await client.ReadAsync<bool>(new("bad", address, PlcDataType.Bool))).Error?.Kind);
        Assert.Equal(new[] { true, false, true, false }, (await client.ReadAsync<bool[]>(new("r", "R100", PlcDataType.Bool, 4))).GetValueOrThrow());
        var result = await client.ReadManyAsync([
            new("one", "MR001.15", PlcDataType.Bool), new("two", "MR00200", PlcDataType.Bool), new("one", "MR115", PlcDataType.Bool)
        ]);
        Assert.Equal(new object[] { false, true, false }, result.Results.Select(r => r.GetValueOrThrow()));
        Assert.True((await client.WriteAsync(new("write", "MR1.15", PlcDataType.Bool, 2), new[] { true, false })).IsSuccess);
        Assert.Equal(new short[] { -1, 2, 42 }, (await client.ReadAsync<short[]>(new("words", "DM00200", PlcDataType.Int16, 3))).GetValueOrThrow());
        Assert.True((await client.WriteAsync(new("write", "EM10", PlcDataType.UInt16, 2), new ushort[] { 1, 65535 })).IsSuccess);
        var failed = await client.WriteAsync(new("w", "FM32767", PlcDataType.UInt16), (ushort)3);
        Assert.Equal(PlcWriteOutcome.Rejected, failed.Outcome);
        Assert.Equal(1u, failed.Error?.NativeCode);
        Assert.Equal(PlcConnectionState.Communicating, client.State);
    }

    [Theory]
    [InlineData("DM65535")]
    [InlineData("DM001.01")]
    [InlineData("D0")]
    [InlineData("EM-1")]
    [InlineData("FM32768")]
    [InlineData("00")]
    [InlineData("MR00")]
    [InlineData("DM 100")]
    public void Word_rejects_ambiguity_and_overflow(string address)
        => Assert.Throws<PlcException>(() => KeyenceAddress.Parse(KeyenceModel.Kv8000BuiltIn, new("word", address, PlcDataType.Int16)));

    [Theory]
    [InlineData("CR0015")]
    [InlineData("R100")]
    public void Restricted_relays_are_read_only(string address)
    {
        var tag = new PlcTagRequest("input", address, PlcDataType.Bool);
        Assert.True(KeyenceAddress.Parse(KeyenceModel.Kv8000BuiltIn, tag).Bits);
        Assert.Equal(PlcErrorKind.Unsupported, Assert.Throws<PlcException>(() => KeyenceAddress.Parse(KeyenceModel.Kv8000BuiltIn, tag, true)).Error.Kind);
    }

    [Theory]
    [InlineData("65536\r\n")]
    [InlineData("2\r\n")]
    [InlineData("00001 00002\r\n")]
    [InlineData("00001\n\r\n")]
    [InlineData("E!\r\n")]
    [InlineData("00A01\r\n")]
    public async Task Bad_fields_and_terminators(string response)
    {
        await using var peer = new TcpPeer(Script((Bytes("RD DM0.U\r"), Bytes(response))));
        await using var client = new KeyenceHostLinkClient(KeyenceModel.Kv5000BuiltIn, new("127.0.0.1", peer.Port));
        await client.ConnectAsync();
        Assert.Equal(PlcErrorKind.Frame, (await client.ReadAsync<ushort>(new("d", "DM0", PlcDataType.UInt16))).Error?.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
    }
}
