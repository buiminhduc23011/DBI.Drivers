using System.Net.Sockets;
using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.Omron.Fins;

namespace DBI.Drivers.Tests.Contract;

public sealed class OmronHostLinkContract : PlcClientContract
{
    internal static PlcStreamOptions SimulatedSerial(PlcConnectionOptions options) => new(async ct =>
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(options.Host, options.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch { socket.Dispose(); throw; }
    })
    {
        ConnectTimeout = options.ConnectTimeout, TransactionTimeout = options.TransactionTimeout, MaxPending = options.MaxPending,
        ReadRetries = options.ReadRetries, RetryDelay = options.RetryDelay
    };

    protected override IPlcClient Create(PlcConnectionOptions options, PlcSessionServices? services = null)
        => new OmronHostLinkClient(new(SimulatedSerial(options), 12), services);
    protected override PlcTagRequest Tag => new("d", "DM10", PlcDataType.UInt16);
    internal static string AsHex(string line) => Convert.ToHexString(Encoding.ASCII.GetBytes(line + "\r"));
    protected override string Read => AsHex("@12FA000000000010182000A0000010E*");
    protected override string Success => AsHex("@12FA004000000001010000199544*");
    protected override string Write => AsHex("@12FA000000000010282000A000001199509*");
    protected override string Ack => AsHex("@12FA00400000000102000043*");
    protected override string Error => AsHex("@12FA00400000000101110343*");
    protected override uint NativeCode => 0x1103;
}
