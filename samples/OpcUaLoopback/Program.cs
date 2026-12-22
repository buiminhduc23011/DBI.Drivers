using DBI.Drivers.OpcUa;
using Samples;

using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
var ct = stop.Token;
await using var peer = new UaLoopback();
await peer.StartAsync();
peer.TrustServer();
await using var client = new OpcUaClient(peer.Options());
await client.ConnectAsync(ct);
var nodes = await client.BrowseAsync(UaLoopback.Folder, 2, cancellationToken: ct);
var before = (await client.ReadAsync<ushort>(UaLoopback.Counter, ct)).GetValueOrThrow();
var result = await client.WriteAsync(UaLoopback.Counter, (ushort)42, ct);
if (!result.IsSuccess) throw new IOException(result.Outcome.ToString());
var after = (await client.ReadAsync<ushort>(UaLoopback.Counter, ct)).GetValueOrThrow();
Console.WriteLine($"{nodes.Count} nodes, counter {before} -> {after}");
