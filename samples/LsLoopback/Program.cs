using System.Net;
using System.Net.Sockets;
using DBI.Drivers.Core;
using DBI.Drivers.LS;

using var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
var ct = stop.Token;
var peer = SimulateAsync(listener, ct);
var port = ((IPEndPoint)listener.LocalEndpoint).Port;
await using var client = new FEnetClient(new(new("127.0.0.1", port), LsCpu.XgkCpuH, WordOrder.LowFirst));
await client.ConnectAsync(ct);
var tag = new PlcTagRequest("number", "D100", PlcDataType.UInt32);
var result = await client.WriteAsync(tag, 0x12345678u, ct);
if (!result.IsSuccess) throw new InvalidDataException($"Write outcome {result.Outcome}");
var batch = await client.ReadManyAsync([tag, new("high", "D101", PlcDataType.UInt16)], ct);
if (batch.Results[0].GetValueOrThrow() is not 0x12345678u ||
    batch.Results[1].GetValueOrThrow() is not (ushort)0x1234)
    throw new InvalidDataException("XGT read-back mismatch.");
await client.DisconnectAsync(ct);
await peer;
Console.WriteLine($"D100..101 = {batch.Results[0].Value:X8}  D101 = {batch.Results[1].Value:X4}");

static async Task SimulateAsync(TcpListener listener, CancellationToken ct)
{
    using var connection = await listener.AcceptTcpClientAsync(ct);
    var stream = connection.GetStream();
    async Task Expect(string frame)
    {
        var expected = Convert.FromHexString(frame);
        var actual = new byte[expected.Length];
        await stream.ReadExactlyAsync(actual, ct);
        if (!actual.SequenceEqual(expected)) throw new InvalidDataException("Unexpected FEnet request.");
    }
    await Expect("4C5349532D58475400000000A033000016000044580014000000010006002544423230300400");
    var memory = new byte[4];
    await stream.ReadExactlyAsync(memory, ct);
    await stream.WriteAsync(Convert.FromHexString("4C5349532D58475400000101A01100000A00001859001400000000000100"), ct);
    await Expect("4C5349532D58475400000000A033010012000041540014000000010006002544423230300400");
    await stream.WriteAsync(Convert.FromHexString("4C5349532D58475400000101A01101001000001F550014000000000001000400"), ct);
    await stream.WriteAsync(memory, ct);
}
