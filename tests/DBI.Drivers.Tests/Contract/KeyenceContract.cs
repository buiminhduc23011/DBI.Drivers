using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.Keyence;

namespace DBI.Drivers.Tests.Contract;

public class KeyenceContract : PlcClientContract
{
    static string Bytes(string s) => Convert.ToHexString(Encoding.ASCII.GetBytes(s));
    protected override IPlcClient Create(PlcConnectionOptions options, PlcSessionServices? services = null)
        => new KeyenceHostLinkClient(KeyenceModel.Kv8000BuiltIn, options, services);
    protected override PlcTagRequest Tag => new("demo", "DM100", PlcDataType.UInt16);
    protected override string Read => Bytes("RD DM100.U\r");
    protected override string Write => Bytes("WR DM100.U 06549\r");
    protected override string Success => Bytes("06549\r\n");
    protected override string Ack => Bytes("OK\r\n");
    protected override string Error => Bytes("E0\r\n");
    protected override uint NativeCode => 0;
}
