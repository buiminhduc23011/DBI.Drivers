using System.Net;
using System.Net.Sockets;
using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.LS;

using var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
var endpoint = listener.LocalEndpoint;
using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
var ct = stop.Token;
var peer = SimulateAsync(listener, ct);
var transport = new PlcStreamOptions(async token =>
{
    var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
    try
    {
        await socket.ConnectAsync(endpoint, token);
        return new NetworkStream(socket, ownsSocket: true);
    }
    catch { socket.Dispose(); throw; }
});
await using var client = new CnetClient(new(transport, LsCpu.XgbXbcH, WordOrder.LowFirst, 1));
await client.ConnectAsync(ct);
var tag = new PlcTagRequest("value", "M230", PlcDataType.UInt16);
var outcome = await client.WriteAsync(tag, (ushort)255, ct);
if (!outcome.IsSuccess) throw new InvalidDataException($"Write outcome {outcome.Outcome}");
ushort value = (await client.ReadAsync<ushort>(tag, ct)).GetValueOrThrow();
if (value != 255) throw new InvalidDataException("Unexpected Cnet response.");
await client.DisconnectAsync(ct);
await peer;
Console.WriteLine($"Cnet M230 = {value}");

static async Task SimulateAsync(TcpListener listener, CancellationToken ct)
{
    using var connection = await listener.AcceptTcpClientAsync(ct);
    var stream = connection.GetStream();
    async Task Exchange(string request, string response)
    {
        byte[] actual = new byte[request.Length];
        await stream.ReadExactlyAsync(actual, ct);
        if (!Encoding.ASCII.GetBytes(request).SequenceEqual(actual)) throw new InvalidDataException("Unexpected Cnet request.");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(response), ct);
    }
    await Exchange("\u000501wSS0106%MW23000FF\u000498", "\u000601wSS\u000387");
    await Exchange("\u000501rSS0106%MW230\u0004A7", "\u000601rSS010200FF\u000331");
}
