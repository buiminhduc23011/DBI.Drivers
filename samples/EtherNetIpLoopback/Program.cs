using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using DBI.Drivers.EtherNetIP;

using var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
var ct = timeout.Token;
var peer = ServeAsync(listener, ct);
await using var client = new EtherNetIpClient(new(new("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port)));
await client.ConnectAsync(ct);
var reply = await client.GetAttributeAsync(1, 1, 1, ct);
if (!reply.IsSuccess || reply.Data.Length != 2 || BinaryPrimitives.ReadUInt16LittleEndian(reply.Data.Span) != 47)
    throw new InvalidDataException("Unexpected simulated Identity attribute.");
await client.DisconnectAsync(ct);
await peer;
Console.WriteLine("Identity attribute = 47, session closed.");

static async Task ServeAsync(TcpListener listener, CancellationToken ct)
{
    using var connection = await listener.AcceptTcpClientAsync(ct);
    var stream = connection.GetStream();
    async Task ExpectAsync(string hex)
    {
        byte[] expected = Convert.FromHexString(hex);
        var buffer = new byte[expected.Length];
        await stream.ReadExactlyAsync(buffer, ct);
        if (!buffer.SequenceEqual(expected)) throw new InvalidDataException("Unexpected request.");
    }
    await ExpectAsync("65000400000000000000000001000000000000000000000001000000");
    await stream.WriteAsync(Convert.FromHexString("65000400785634120000000001000000000000000000000001000000"), ct);
    await ExpectAsync("6F0018007856341200000000020000000000000000000000" +
                      "000000000000020000000000B20008000E03200124013001");
    await stream.WriteAsync(Convert.FromHexString("6F0016007856341200000000020000000000000000000000" +
        "000000000000020000000000B20006008E0000002F00"), ct);
    await ExpectAsync("660000007856341200000000030000000000000000000000");
}
