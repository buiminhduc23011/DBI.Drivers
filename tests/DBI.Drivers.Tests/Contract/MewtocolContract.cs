using DBI.Drivers.Core;
using DBI.Drivers.Panasonic;
using static DBI.Drivers.Tests.Contract.OmronHostLinkContract;

namespace DBI.Drivers.Tests.Contract;

public abstract class MewtocolContract : PlcClientContract
{
    protected override PlcTagRequest Tag => new("dt", "DT100", PlcDataType.UInt16);
    protected override string Read => AsHex("%01#RDD001000010055");
    protected override string Success => AsHex("%01$RD951912");
    protected override string Write => AsHex("%01#WDD0010000100951954");
    protected override string Ack => AsHex("%01$WD13");
    protected override string Error => AsHex("%01!6003");
    protected override uint NativeCode => 0x60;
}

public sealed class MewtocolSerialContract : MewtocolContract
{
    protected override IPlcClient Create(PlcConnectionOptions options, PlcSessionServices? services = null) =>
        new MewtocolClient(new(SimulatedSerial(options), PanasonicCpu.Fp0rC32, 1, WordOrder.LowFirst), services);
}

public sealed class MewtocolLanContract : MewtocolContract
{
    protected override IPlcClient Create(PlcConnectionOptions options, PlcSessionServices? services = null) =>
        new MewtocolClient(new(options, PanasonicCpu.Fp7Cps4Re, 1, WordOrder.HighFirst), services);
}
