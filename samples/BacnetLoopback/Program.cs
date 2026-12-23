using DBI.Drivers.Bacnet;
using Samples.Bacnet;

using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
var ct = stop.Token;
await using var device = new BacnetPeer();
await using var client = new BacnetIpClient(new(new("127.0.0.1", device.Port), 42));
await client.ConnectAsync(ct);
var obj = new BacnetObjectId(2, 3);
var present = new BacnetTag("level", new(obj, BacnetProperty.PresentValue));
var name = new BacnetTag("name", new(obj, BacnetProperty.ObjectName));
var read = await client.ReadManyAsync([name, present, present], ct);
if (!read.IsGood || device.MultipleReads != 1) throw new InvalidDataException("RPM failed.");
await using var watch = await client.SubscribeCovAsync(obj, cancellationToken: ct);
var before = await watch.Changes.ReadAsync(ct);
var ack = await client.WriteAsync(present, new(BacnetType.Real, 21.5f), 8, ct);
if (!ack.IsSuccess || device.LastPriority != 8) throw new InvalidDataException($"Write outcome {ack.Outcome}");
var after = await watch.Changes.ReadAsync(ct);
float result = (await client.ReadAsync<float>(present, ct)).GetValueOrThrow();
await watch.DisposeAsync();
if (!watch.CancellationConfirmed || result != 21.5f || after.Changes[0].Value.Get<float>() != result)
    throw new InvalidDataException("COV or read-back failed.");
Console.WriteLine($"{read.Results[0].Value!.Data} COV {before.Changes[0].Value.Data} -> {result}, priority {device.LastPriority}");
