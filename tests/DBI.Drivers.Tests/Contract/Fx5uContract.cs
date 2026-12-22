using DBI.Drivers.Core;
using DBI.Drivers.Mitsubishi;

namespace DBI.Drivers.Tests.Contract;

public class Fx5uContract : PlcClientContract
{
    protected override IPlcClient Create(PlcConnectionOptions options, PlcSessionServices? services = null)
        => new MitsubishiClient(new(options), services);
    protected override PlcTagRequest Tag => new("demo", "D100", PlcDataType.UInt16);
    protected override string Read => "500000FFFF0300 0C00 0000 0104 0000 640000 A8 0100";
    protected override string Write => "500000FFFF0300 0E00 0000 0114 0000 640000 A8 0100 9519";
    protected override string Success => "D00000FFFF0300 0400 0000 9519";
    protected override string Ack => "D00000FFFF0300 0200 0000";
    protected override string Error => "D00000FFFF0300 0B00 51C0 00FFFF0300 01040000";
    protected override uint NativeCode => 0xC051;
}
