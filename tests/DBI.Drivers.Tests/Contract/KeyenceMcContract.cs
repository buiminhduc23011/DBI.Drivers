using DBI.Drivers.Core;
using DBI.Drivers.Keyence;

namespace DBI.Drivers.Tests.Contract;

// Synthetic test allocation. No real KV device code is inferred from this example.
public class KeyenceMcContract : PlcClientContract
{
    protected override IPlcClient Create(PlcConnectionOptions options, PlcSessionServices? services = null)
        => new KeyenceMcClient(KeyenceModel.Kv8000BuiltIn, new(options),
            [new("DM", 120, 6, new(0xb4, 10), true)], services);
    protected override PlcTagRequest Tag => new("sample", "DM122", PlcDataType.UInt16);
    protected override string Read => "500000FFFF0300 0C00 0000 0104 0000 0C0000 B4 0100";
    protected override string Write => "500000FFFF0300 0E00 0000 0114 0000 0C0000 B4 0100 9519";
    protected override string Success => "D00000FFFF0300 0400 0000 9519";
    protected override string Ack => "D00000FFFF0300 0200 0000";
    protected override string Error => "D00000FFFF0300 0B00 51C0 00FFFF0300 01040000";
    protected override uint NativeCode => 0xC051;

    [Fact]
    public async Task No_implicit_alias_or_crossing_of_window()
    {
        await using var client = new KeyenceMcClient(KeyenceModel.Kv8000BuiltIn, new(new("127.0.0.1", 1)),
            [new("DM", 122, 1, new(0xb4, 0))]);
        Assert.False(client.Capabilities.HasFlag(DriverCapabilities.Write));
        Assert.Equal(PlcErrorKind.Unsupported, (await client.WriteAsync(Tag, (ushort)1)).Error?.Kind);
        Assert.Equal(PlcErrorKind.Address, (await client.ReadAsync<ushort>(Tag with { Address = "EM122" })).Error?.Kind);
        Assert.Equal(PlcErrorKind.Address, (await client.ReadAsync<ushort[]>(Tag with { Count = 2 })).Error?.Kind);
        Assert.Throws<ArgumentException>(() => new KeyenceMcClient(KeyenceModel.Kv8000BuiltIn, new(new("127.0.0.1", 1)),
            [new("DM", 0, 2, new(0xa8, 0)), new("EM", 0, 1, new(0xa8, 1))]));
    }
}
