using System.Net.Sockets;
using System.Reflection;
using DBI.Drivers.Siemens;
using Sharp7;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Loopback;

public class SiemensCompatTests
{
    const string Read = "0300001F 02F080 320100000500000E0000 0401120A10";
    const string Connect = "03000016 11E00000000100 C0010A C102";
    const string Negotiate = "03000019 02F080 32010000040000080000 F0000001000101E0";
    const string WriteOk = "03000016 02F080 320300000500000200010000 0501 FF";

    // Sharp7 1.1.84 MsgSocket probes the port before opening the ISO connection.
    static async Task Probe(NetworkStream stream, CancellationToken ct) =>
        Assert.Equal(0, await stream.ReadAsync(new byte[1], ct));

    // The public legacy config fixes TCP port 102. Attach an actual Sharp7 connection to a dynamic loopback
    // port from tests only, leaving the four legacy public surfaces and assembly references unchanged.
    static SiemensS7Client Attach(PlcConfig config, int port)
    {
        var native = new S7Client { PLCPort = port, ConnTimeout = 2000, RecvTimeout = 3000, SendTimeout = 3000 };
        var type = typeof(SiemensS7Client);
        type.GetMethod("ConfigureClientConnection", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [native, config]);
        int status = config.UseTsapConnection ? native.Connect() : native.ConnectTo(config.Ip, config.Rack, config.Slot);
        Assert.True(status == 0, native.ErrorText(status));
        Assert.Equal(240, native.PduSizeNegotiated);
        var client = new SiemensS7Client(config);
        type.GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(client, native);
        return client;
    }

    static Func<NetworkStream, CancellationToken, Task> Scenario(string tsap, params (string, string)[] commands) =>
        Script([(Connect + tsap, "03000016 11D00001000100 C0010A C102" + tsap),
            (Negotiate, "0300001B 02F080 320300000400000800000000 F0000001000100F0"), .. commands]);

    static string ReturnData(params byte[] data) =>
        $"0300{25 + data.Length:X4} 02F080 3203000005000002{4 + data.Length:X4}0000 0401 FF04{data.Length * 8:X4} " +
        Convert.ToHexString(data);

    [Fact]
    public async Task Explicit_tsap_V_memory_DB1_real_and_bit_write()
    {
        await using var peer = new TcpPeer(Probe, Scenario("1000 C202 0200",
            (Read + "02 0004 0001 84 000320", ReturnData(0x41, 0x48, 0, 0)),
            ("03000027 02F080 320100000500000E0008 0501120A10 02 0004 0001 84 000320 00040020 C0200000", WriteOk),
            ("03000024 02F080 320100000500000E0005 0501120A10 01 0001 0001 84 000327 00030001 01", WriteOk)));
        using var client = Attach(new() { LocalTsap = "10.00", RemoteTsap = "0x0200" }, peer.Port);
        var tag = new PlcTag { Address = "VD100", DataType = "Real" };
        Assert.Equal(12.5f, client.ReadValue(tag));
        client.WriteValue(tag, -2.5f);
        client.WriteValue(new() { Address = "V100.7", DataType = "Bool" }, true);
        client.Disconnect();
        Assert.False(client.IsConnected);
    }

    [Fact]
    public async Task Rack_slot_uses_basic_and_negotiated_pdu_splits_DB_read()
    {
        var sequence = Enumerable.Range(0, 224).Select(n => (byte)n).ToArray();
        await using var peer = new TcpPeer(Probe, Scenario("0100 C202 0322",
            (Read + "02 00DE 0007 84 000010", ReturnData(sequence[..222])),
            (Read + "02 0002 0007 84 000700", ReturnData(sequence[222..]))));
        using var client = Attach(new() { UseTsapConnection = false, Rack = 1, Slot = 2 }, peer.Port);
        var block = client.ReadBlock(new() { AreaType = PlcAreaType.DataBlock, AreaNumber = 7, StartAddress = 2, Length = 224 });
        Assert.Equal(sequence, block);
    }

    [Theory]
    [InlineData("C7", "1E 0001 0000 1E 000007")]
    [InlineData("T12", "1F 0001 0000 1F 00000C")]
    public async Task Smart_direct_counter_timer_returns_raw_word(string address, string suffix)
    {
        await using var peer = new TcpPeer(Probe, Scenario("0100 C202 0301", (Read + suffix, ReturnData(0x12, 0x34))));
        using var client = Attach(new() { UseTsapConnection = false, Slot = 1 }, peer.Port);
        Assert.Equal((ushort)0x1234, client.ReadValue(new() { Address = address, DataType = "Word" }));
    }

    [Fact]
    public async Task Real_item_error_keeps_session_for_a_later_good_DB_read()
    {
        await using var peer = new TcpPeer(Probe, Scenario("1000 C202 0200",
            (Read + "02 0004 0001 84 000320", "03000019 02F080 320300000500000200040000 0401 05000000"),
            (Read + "02 0004 0001 84 000320", ReturnData(0x41, 0x48, 0, 0))));
        using var client = Attach(new() { LocalTsap = "10.00" }, peer.Port);
        var tag = new PlcTag { Address = "VD100", DataType = "Real" };
        var error = Assert.Throws<SiemensS7Exception>(() => client.ReadValue(tag));
        Assert.False(error.IsTransportError);
        Assert.Equal(S7Consts.errCliAddressOutOfRange, error.Code);
        Assert.Equal(12.5f, client.ReadValue(tag));
    }

    [Fact]
    public async Task SMART_unsupported_area_can_fall_back_to_Sharp7_native_counter()
    {
        await using var peer = new TcpPeer(Probe, Scenario("0100 C202 0301",
            (Read + "1E 0001 0000 1E 000007", "03000019 02F080 320300000500000200040000 0401 05000000"),
            (Read + "1C 0001 0000 1C 000007", "0300001B 02F080 320300000500000200060000 0401 FF090002 0042")));
        using var client = Attach(new() { UseTsapConnection = false, Slot = 1 }, peer.Port);
        Assert.Equal((ushort)0x0042, client.ReadValue(new() { Address = "C7", DataType = "Word" }));
    }

    [Fact]
    public async Task Truncated_first_DB_chunk_must_not_be_filled_from_request_bytes_or_hidden_by_a_later_chunk()
    {
        await using var peer = new TcpPeer(Probe, Scenario("0100 C202 0322",
            (Read + "02 00DE 0007 84 000010", ReturnData(0x11))));
        using var client = Attach(new() { UseTsapConnection = false, Rack = 1, Slot = 2 }, peer.Port);
        var error = Assert.Throws<SiemensS7Exception>(() =>
            client.ReadBlock(new() { AreaType = PlcAreaType.DataBlock, AreaNumber = 7, StartAddress = 2, Length = 224 }));
        Assert.Equal(S7Consts.errIsoInvalidDataSize, error.Code);
        Assert.False(client.IsConnected);
    }

    [Fact]
    public async Task Truncated_data_block_is_a_transport_error()
    {
        await using var peer = new TcpPeer(Probe, Scenario("1000 C202 0200",
            (Read + "02 0004 0001 84 000320", ReturnData(0x41, 0x48))));
        using var client = Attach(new() { LocalTsap = "10.00" }, peer.Port);
        var error = Assert.Throws<SiemensS7Exception>(() => client.ReadValue(new() { Address = "VD100", DataType = "Real" }));
        Assert.Equal(S7Consts.errIsoInvalidDataSize, error.Code);
        Assert.False(client.IsConnected);
    }

    [Fact]
    public async Task Truncated_smart_reply_must_not_return_stale_bytes_from_the_reusable_buffer()
    {
        await using var peer = new TcpPeer(Probe, Scenario("0100 C202 0301",
            (Read + "1E 0001 0000 1E 000007", ReturnData())));
        using var client = Attach(new() { UseTsapConnection = false, Slot = 1 }, peer.Port);
        var error = Assert.Throws<SiemensS7Exception>(() => client.ReadValue(new() { Address = "C7", DataType = "Word" }));
        Assert.True(error.IsTransportError);
        Assert.False(client.IsConnected);
    }
}
