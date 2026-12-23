using DBI.Drivers.Beckhoff;
using DBI.Drivers.Core;
using Samples.Beckhoff;

using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
var ct = stop.Token;
await using var peer = new AdsPeer();
await using var client = new BeckhoffClient(new("127.0.0.1.1.2", 851, peer.Port));
await client.ConnectAsync(ct);
var count = new PlcTagRequest("count", "MAIN.Count", PlcDataType.Int32);
var group = await client.ReadManyAsync([count, new("switch", "MAIN.Enabled", PlcDataType.Bool)], ct);
if (!group.IsGood || (int)group.Results[0].GetValueOrThrow() != 42) return 1;
await using var watch = await client.WatchAsync(count, cancellationToken: ct);
await client.ReconnectAsync(ct);
var gap = await watch.Values.ReadAsync(ct);
if (gap.Quality != PlcQuality.Uncertain || !(await client.WriteAsync(count, 43, ct)).IsSuccess) return 2;
var sample = await watch.Values.ReadAsync(ct);
Console.WriteLine($"ADS {sample.Id} = {sample.GetValueOrThrow()}, sessions = {peer.Sessions}, gaps = {watch.Gaps}");
return sample.Value is 43 && peer.Added == 2 && peer.Writes == 1 ? 0 : 3;
