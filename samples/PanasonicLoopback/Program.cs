using System.Net;
using System.Net.Sockets;
using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.Panasonic;

using var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
var ct = stop.Token;
var peer = SimulateAsync(listener, ct);
var endpoint = new PlcConnectionOptions("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
await using var client = new MewtocolClient(new(endpoint, PanasonicCpu.Fp7Cps3Re, 1, WordOrder.LowFirst));
await client.ConnectAsync(ct);
var tag = new PlcTagRequest("total", "DT100", PlcDataType.UInt32);
var write = await client.WriteAsync(tag, 0x12345678u, ct);
if (!write.IsSuccess) throw new InvalidDataException($"Write outcome {write.Outcome}");
var read = await client.ReadManyAsync([tag, new("high", "DT101", PlcDataType.UInt16),
    new("edge", "RF", PlcDataType.Bool, 2)], ct);
var bits = (bool[])read.Results[2].GetValueOrThrow();
if (read.Results[0].GetValueOrThrow() is not 0x12345678u ||
    read.Results[1].GetValueOrThrow() is not (ushort)0x1234 || !bits[0] || bits[1])
    throw new InvalidDataException("Read-back mismatch.");
await client.DisconnectAsync(ct);
await peer;
Console.WriteLine($"DT100..101 = {read.Results[0].Value:X8}  RF = {bits[0]}  R10 = {bits[1]}");

static async Task SimulateAsync(TcpListener listener, CancellationToken ct)
{
    using var connection = await listener.AcceptTcpClientAsync(ct);
    var stream = connection.GetStream();
    async Task Exchange(string request, string response)
    {
        byte[] actual = new byte[request.Length + 1];
        await stream.ReadExactlyAsync(actual, ct);
        if (!Encoding.ASCII.GetBytes(request + "\r").SequenceEqual(actual)) throw new InvalidDataException("Unexpected MEWTOCOL request.");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(response + "\r"), ct);
    }
    await Exchange("%01#WDD00100001017856341259", "%01$WD13");
    await Exchange("%01#RDD001000010154", "%01$RD785634121E");
    await Exchange("%01#RCP2R000FR001003", "%01$RC1010");
}
