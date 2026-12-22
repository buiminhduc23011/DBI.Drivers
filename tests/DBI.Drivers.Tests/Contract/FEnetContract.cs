using DBI.Drivers.Core;
using DBI.Drivers.LS;
using static DBI.Drivers.Tests.Loopback.TcpPeer;

namespace DBI.Drivers.Tests.Contract;

public sealed class FEnetContract : PlcClientContract
{
    protected override IPlcClient Create(PlcConnectionOptions options, PlcSessionServices? services = null) =>
        new FEnetClient(new(options, LsCpu.XgkCpuH, WordOrder.LowFirst), services);
    protected override PlcTagRequest Tag => new("m", "%MW0", PlcDataType.UInt16);
    protected override string Read => "4C5349532D58475400000000A03300000E00003C54000200000001000400254D5730";
    protected override string Success => "4C5349532D58475400000101A01100000E00001C5500020008010000010002009519";
    protected override string Write => "4C5349532D58475400000000A03300001200004058000200000001000400254D573002009519";
    protected override string Ack => "4C5349532D58475400000101A01100000A00001859000200000000000100";
    protected override string Error => "4C5349532D58475400000101A011000009000017550002000000FFFF04";
    protected override uint NativeCode => 4;
    protected override string At(string frame, int sequence)
    {
        var bytes = Hex(frame);
        bytes[14] = (byte)(sequence - 1);
        bytes[19] += bytes[14];
        return Convert.ToHexString(bytes);
    }
}
