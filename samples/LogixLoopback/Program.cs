using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using DBI.Drivers.AllenBradley;
using DBI.Drivers.Core;

using var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
var ct = stop.Token;
var peer = SimulateAsync(listener, ct);
var port = ((IPEndPoint)listener.LocalEndpoint).Port;
await using var client = new LogixClient(new(new("127.0.0.1", port), LogixController.CompactLogix5069));
await client.ConnectAsync(ct);
var tag = new PlcTagRequest("quantity", "CartonSize", PlcDataType.Int32);
var result = await client.WriteAsync(tag, 14, ct);
if (!result.IsSuccess) throw new InvalidDataException($"Write outcome {result.Outcome}");
var value = (await client.ReadAsync<int>(tag, ct)).GetValueOrThrow();
if (value != 14) throw new InvalidDataException("Read-back mismatch.");
await client.DisconnectAsync(ct);
await peer;
Console.WriteLine($"CartonSize = {value}");

static async Task SimulateAsync(TcpListener listener, CancellationToken ct)
{
    using var connection = await listener.AcceptTcpClientAsync(ct);
    var stream = connection.GetStream();
    async Task Expect(string hex)
    {
        var expected = Convert.FromHexString(hex);
        var actual = new byte[expected.Length];
        await stream.ReadExactlyAsync(actual, ct);
        if (!actual.SequenceEqual(expected)) throw new InvalidDataException("Unexpected Logix request.");
    }
    Task Send(string hex) => stream.WriteAsync(Convert.FromHexString(hex), ct).AsTask();
    const string prefix = "000000000000020000000000B200";
    const string path = "06910A436172746F6E53697A65";
    await Expect("65000400000000000000000001000000000000000000000001000000");
    await Send("65000400785634120000000001000000000000000000000001000000");
    await Expect("6F0026007856341200000000020000000000000000000000" + prefix + "16004D" + path + "C4000100");
    var bytes = new byte[4];
    await stream.ReadExactlyAsync(bytes, ct);
    int memory = BinaryPrimitives.ReadInt32LittleEndian(bytes);
    await Send("6F0014007856341200000000020000000000000000000000" + prefix + "0400CD000000");
    await Expect("6F0020007856341200000000030000000000000000000000" + prefix + "10004C" + path + "0100");
    await Send("6F001A007856341200000000030000000000000000000000" + prefix + "0A00CC000000C400");
    BinaryPrimitives.WriteInt32LittleEndian(bytes, memory);
    await stream.WriteAsync(bytes, ct);
    await Expect("660000007856341200000000040000000000000000000000");
}
