using System.Net;
using System.Net.Sockets;
using DBI.Drivers.Core;
using DBI.Drivers.Omron.Fins;

using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
using var peer = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
var ct = stop.Token;
var port = ((IPEndPoint)peer.Client.LocalEndPoint!).Port;
await using var client = new FinsUdpClient(new(new("127.0.0.1", port), 2, 5));
await client.ConnectAsync(ct);
var tag = new PlcTagRequest("value", "WR5", PlcDataType.UInt32);
var write = client.WriteAsync(tag, 0x12345678u, ct);
var command = await peer.ReceiveAsync(ct);
if (!command.Buffer.SequenceEqual(Convert.FromHexString("800002000200000500000102B1000500000256781234")))
    throw new InvalidDataException();
var words = command.Buffer[18..];
await peer.SendAsync(Convert.FromHexString("C000020005000002000001020000"), command.RemoteEndPoint, ct);
if (!(await write).IsSuccess) throw new IOException();
var read = client.ReadAsync<uint>(tag, ct);
command = await peer.ReceiveAsync(ct);
if (!command.Buffer.SequenceEqual(Convert.FromHexString("800002000200000500010101B10005000002")))
    throw new InvalidDataException();
byte[] response = [.. Convert.FromHexString("C000020005000002000101010000"), .. words];
await peer.SendAsync(response, command.RemoteEndPoint, ct);
var value = (await read).GetValueOrThrow();
if (value != 0x12345678u) throw new InvalidDataException();
Console.WriteLine($"WR5..6 = 0x{value:X8}");
