using DBI.Drivers.FactoryIO;
using Samples;

using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
var ct = stop.Token;
await using var peer = new FactoryIOPeer(4);
await using var client = new FactoryIOClient(new() { Connection = new("127.0.0.1", peer.Port) });
await client.ConnectAsync(ct);
var sensor = client.Tags.Single(tag => tag.Id == "in").Request();
var actuator = client.Tags.Single(tag => tag.Id == "out").Request();
var before = await client.ReadManyAsync([sensor, actuator], ct);
bool detected = (bool)before.Results[0].GetValueOrThrow();
var write = await client.WriteAsync(actuator, detected, ct);
if (!write.IsSuccess) throw new IOException(write.Outcome.ToString());
var after = await client.ReadManyAsync([sensor, actuator], ct);
bool running = (bool)after.Results[1].GetValueOrThrow();
if (!running || !peer.Motor || peer.Writes != 1) throw new InvalidDataException();
Console.WriteLine($"Factory I/O loopback, sensor = {detected}, conveyor = {running}, requests = {peer.Requests}");
