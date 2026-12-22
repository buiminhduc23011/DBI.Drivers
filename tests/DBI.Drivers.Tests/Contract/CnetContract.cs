using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.LS;

namespace DBI.Drivers.Tests.Contract;

public sealed class CnetContract : PlcClientContract
{
    protected override IPlcClient Create(PlcConnectionOptions options, PlcSessionServices? services = null) =>
        new CnetClient(new(OmronHostLinkContract.SimulatedSerial(options), LsCpu.XgkCpuS, WordOrder.LowFirst, 1), services);
    protected override PlcTagRequest Tag => new("m", "%MW230", PlcDataType.UInt16);
    internal static string Bytes(string text) => Convert.ToHexString(Encoding.ASCII.GetBytes(text));
    protected override string Read => Bytes("\u000501rSS0106%MW230\u0004A7");
    protected override string Success => Bytes("\u000601rSS01021995\u00031D");
    protected override string Write => Bytes("\u000501wSS0106%MW2301995\u000484");
    protected override string Ack => Bytes("\u000601wSS\u000387");
    protected override string Error => Bytes("\u001501rSS1132\u000358");
    protected override uint NativeCode => 0x1132;
}
