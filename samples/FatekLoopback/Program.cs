using System.Net;
using System.Net.Sockets;
using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.Fatek;

using var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
var ct = stop.Token;
var endpoint = new PlcConnectionOptions("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
var peer = SimulateAsync(listener, ct);
await using var client = new FbsClient(new(endpoint, 1));
await client.ConnectAsync(ct);
var pair = new PlcTagRequest("pair", "R12", PlcDataType.UInt16, 2);
var write = await client.WriteAsync(pair, new ushort[] { 0x10A5, 0x7FC4 }, ct);
if (!write.IsSuccess) throw new InvalidDataException($"Write result {write.Outcome}");
var values = await client.ReadManyAsync([pair, new("dword", "R12", PlcDataType.UInt32),
    new("next", "R14", PlcDataType.UInt16)], ct);
if (values.Results[1].GetValueOrThrow() is not 0x7FC410A5u ||
    values.Results[2].GetValueOrThrow() is not (ushort)1) throw new InvalidDataException("Unexpected registers.");
await peer;
Console.WriteLine($"R13:R12 = {values.Results[1].Value:X8}, R14 = {values.Results[2].Value}");

static async Task SimulateAsync(TcpListener listener, CancellationToken ct)
{
    using var connection = await listener.AcceptTcpClientAsync(ct);
    var stream = connection.GetStream();
    async Task Exchange(string request, string reply)
    {
        var actual = new byte[request.Length + 2];
        await stream.ReadExactlyAsync(actual, ct);
        if (Encoding.ASCII.GetString(actual) != "\u0002" + request + "\u0003")
            throw new InvalidDataException("Unexpected FBs frame.");
        await stream.WriteAsync(Encoding.ASCII.GetBytes("\u0002" + reply + "\u0003"), ct);
    }
    await Exchange("014702R0001210A57FC440", "01470FE");
    await Exchange("014603R0001275", "0146010A57FC4000189");
}
