using DBI.Drivers.Core;
using DBI.Drivers.Mitsubishi;
using Samples;

using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
var ct = stop.Token;
await using var peer = new Fx5uSimulator();
await using var client = new MitsubishiClient(new(new("127.0.0.1", peer.Port)));
await client.ConnectAsync(ct);
PlcTagRequest[] tags =
[
    new("first", "D100", PlcDataType.UInt16),
    new("next", "D101", PlcDataType.UInt16),
    new("relay", "M100", PlcDataType.Bool),
    new("combined", "D100", PlcDataType.UInt32),
    new("real", "D102", PlcDataType.Float32)
];
var result = await client.ReadManyAsync(tags, ct);
foreach (var item in result.Results) Console.WriteLine($"{item.Id} = {item.GetValueOrThrow()}");
if (peer.Requests.Count != 2 || (uint)result.Results[3].Value! != 0x12021995 || (float)result.Results[4].Value! != 0.75f)
    throw new InvalidDataException("Unexpected initial snapshot.");

var write = await client.WriteAsync(tags[3], 0xFEDCBA98u, ct);
var bit = await client.WriteAsync(tags[2], false, ct);
if (!write.IsSuccess || !bit.IsSuccess) throw new IOException($"Write outcomes {write.Outcome}, {bit.Outcome}");
if ((await client.ReadAsync<uint>(tags[3], ct)).GetValueOrThrow() != 0xFEDCBA98 ||
    (await client.ReadAsync<bool>(tags[2], ct)).GetValueOrThrow())
    throw new InvalidDataException("Readback failed.");
Console.WriteLine($"Readback OK ({peer.Requests.Count} requests)");
await client.DisconnectAsync(ct);
