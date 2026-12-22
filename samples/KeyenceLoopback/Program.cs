using System.Net;
using System.Net.Sockets;
using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.Keyence;

using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
using var peer = new TcpListener(IPAddress.Loopback, 0);
peer.Start();
var ct = stop.Token;
async Task SimulateAsync()
{
    using var socket = await peer.AcceptTcpClientAsync(ct);
    var stream = socket.GetStream();
    foreach (var (tx, rx) in new[]
    {
        ("WRS DM10.U 2 00003 00004\r", "OK\r\n"),
        ("RDS DM10.U 2\r", "00003 00004\r\n")
    })
    {
        var buffer = new byte[tx.Length];
        await stream.ReadExactlyAsync(buffer, ct);
        if (Encoding.ASCII.GetString(buffer) != tx) throw new InvalidDataException();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(rx), ct);
    }
}

var simulation = SimulateAsync();
var port = ((IPEndPoint)peer.LocalEndpoint).Port;
await using var client = new KeyenceHostLinkClient(KeyenceModel.Kv8000BuiltIn, new("127.0.0.1", port));
await client.ConnectAsync(ct);
var write = await client.WriteAsync(new("pair", "DM10", PlcDataType.UInt16, 2), new ushort[] { 3, 4 }, ct);
if (!write.IsSuccess) throw new IOException(write.Outcome.ToString());
var batch = await client.ReadManyAsync([new("first", "DM10", PlcDataType.UInt16), new("second", "DM11", PlcDataType.UInt16)], ct);
await simulation;
Console.WriteLine(string.Join(", ", batch.Results.Select(r => $"{r.Id} = {r.GetValueOrThrow()}")));
