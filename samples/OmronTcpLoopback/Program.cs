using System.Net;
using System.Net.Sockets;
using DBI.Drivers.Omron;

using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
using var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
var serve = ServeOnceAsync(listener, deadline.Token);
using var client = new OmronClient("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
client.Connect();
client.WriteDMInt(10, 0x12345678);
int result = client.ReadDMInt(10);
client.Disconnect();
await serve;
if (result != 0x12345678) throw new InvalidDataException("DM read-back mismatch.");
Console.WriteLine($"FINS/TCP DM10 = {result:X8}");

static async Task ServeOnceAsync(TcpListener listener, CancellationToken ct)
{
    using var connection = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
    var stream = connection.GetStream();
    async Task<byte[]> Receive(int size)
    {
        var data = new byte[size];
        await stream.ReadExactlyAsync(data, ct).ConfigureAwait(false);
        return data;
    }
    static void Check(byte[] data, string hex)
    {
        if (Convert.ToHexString(data) != hex) throw new InvalidDataException("Unexpected FINS request.");
    }

    Check(await Receive(20), "46494E530000000C000000000000000000000000");
    await stream.WriteAsync(Convert.FromHexString("46494E530000001000000001000000000000000B00000016"), ct);
    var write = await Receive(38);
    Check(write[..25], "46494E530000001E0000000200000000800002001600000B00");
    Check(write[26..34], "010282000A000002");
    var dm = write[34..];
    await stream.WriteAsync(Convert.FromHexString($"46494E53000000160000000200000000C00002000B00001600{write[25]:X2}01020000"), ct);
    var read = await Receive(34);
    Check(read[..25], "46494E530000001A0000000200000000800002001600000B00");
    Check(read[26..], "010182000A000002");
    var reply = Convert.FromHexString($"46494E530000001A0000000200000000C00002000B00001600{read[25]:X2}01010000");
    await stream.WriteAsync(reply, ct);
    await stream.WriteAsync(dm, ct);
}
