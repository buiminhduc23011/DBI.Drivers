using DBI.Drivers.Core;
using DBI.Drivers.Mitsubishi;

namespace DBI.Drivers.Tests.Contract;

public class Fx3uContract : PlcClientContract
{
    protected override IPlcClient Create(PlcConnectionOptions options, PlcSessionServices? services = null)
        => new MitsubishiClient(new(options) { Model = MitsubishiModel.Fx3UEnetAdp }, services);
    protected override PlcTagRequest Tag => new("demo", "D100", PlcDataType.UInt16);
    protected override string Read => "01FF 0A00 64000000 2044 0100";
    protected override string Write => "03FF 0A00 64000000 2044 0100 9519";
    protected override string Success => "8100 9519";
    protected override string Ack => "8300";
    protected override string Error => "815B 1200";
    protected override uint NativeCode => 0x5B12;
}
