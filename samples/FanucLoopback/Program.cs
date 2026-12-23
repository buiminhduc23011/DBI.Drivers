using DBI.Drivers.Core;
using DBI.Drivers.Fanuc;
using Samples.Fanuc;

using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
var ct = deadline.Token;
var options = new FocasConfiguration("127.0.0.1", 8193, FocasModel.Series0iF, FocasMachine.Machining);
SimulatedFocas? sdk = null;
await using var cnc = new FocasClient(options, () => sdk = new SimulatedFocas());
await cnc.ConnectAsync(ct);
var batch = await cnc.ReadManyAsync([
    new("state", "status.run", PlcDataType.Int16),
    new("mode", "status.aut", PlcDataType.Int16),
    new("s", "actual.spindle", PlcDataType.Int32),
    new("f", "actual.feed", PlcDataType.Int32)], ct);
var items = batch.Results;
if (!batch.IsGood || !items.Select(x => x.Value).SequenceEqual(new object[] { (short)3, (short)1, 2470, 1200 }) ||
    sdk?.Reads != 4) throw new InvalidDataException("Unexpected FOCAS record or count.");
Console.WriteLine($"Simulated {cnc.SystemInfo!.Model}, run {items[0].Value}, S {items[2].Value}, F {items[3].Value}");
await cnc.DisconnectAsync(ct);
if (!sdk.Released) throw new InvalidOperationException("FOCAS handle leaked.");
