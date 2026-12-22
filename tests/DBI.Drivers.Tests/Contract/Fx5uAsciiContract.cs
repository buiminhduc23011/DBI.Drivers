using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.McProtocol;
using DBI.Drivers.Mitsubishi;

namespace DBI.Drivers.Tests.Contract;

public class Fx5uAsciiContract : PlcClientContract
{
    protected override IPlcClient Create(PlcConnectionOptions options, PlcSessionServices? services = null)
        => new MitsubishiClient(new(options) { Frame = McFrame.Ascii3EOctal }, services);
    static string Bytes(string text) => Convert.ToHexString(Encoding.ASCII.GetBytes(text));
    protected override PlcTagRequest Tag => new("demo", "D100", PlcDataType.UInt16);
    protected override string Read => Bytes("500000FF03FF000018000004010000D*0001000001");
    protected override string Write => Bytes("500000FF03FF00001C000014010000D*00010000011995");
    protected override string Success => Bytes("D00000FF03FF00000800001995");
    protected override string Ack => Bytes("D00000FF03FF0000040000");
    protected override string Error => Bytes("D00000FF03FF000016C05100FF03FF0004010000");
    protected override uint NativeCode => 0xC051;
}
