using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.Fatek;

namespace DBI.Drivers.Tests.Contract;

public class FbsContract : PlcClientContract
{
    internal static string Frame(string value) => Convert.ToHexString(Encoding.ASCII.GetBytes("\u0002" + value + "\u0003"));
    protected override IPlcClient Create(PlcConnectionOptions options, PlcSessionServices? services = null) =>
        new FbsClient(new(options, 1), services);
    protected override PlcTagRequest Tag => new("r", "R100", PlcDataType.UInt16);
    protected override string Read => Frame("014601R0010071");
    protected override string Success => Frame("014601995D5");
    protected override string Write => Frame("014701R0010019954A");
    protected override string Ack => Frame("01470FE");
    protected override string Error => Frame("0146A0E");
    protected override uint NativeCode => 10;
}

public sealed class FbsSerialContract : FbsContract
{
    protected override IPlcClient Create(PlcConnectionOptions options, PlcSessionServices? services = null) =>
        new FbsClient(new(OmronHostLinkContract.SimulatedSerial(options), 1), services);
}
