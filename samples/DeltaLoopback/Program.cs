using DBI.Drivers.Core;
using DBI.Drivers.Delta.PLC;
using DBI.Drivers.Modbus.Profiles;
using DBI.Drivers.Modbus.Server;

var store = new ModbusStore(65536, 65536, 65536, 65536);
await using var server = new ModbusTcpServer(store);
await server.StartAsync();
int port = server.LocalEndpoint!.Port;
using (var legacy = new DeltaClient("127.0.0.1", port, DeltaConnectionType.TcpAS))
{
    legacy.Connect();
    legacy.WriteDInt(2, 0x12345678);
    legacy.WriteY(16, [true]);
}

using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
var ct = timeout.Token;
await using var client = new ModbusTcpClient(new("127.0.0.1", port), 1, new DeltaModbusProfile(DeltaModel.As228TA));
await client.ConnectAsync(ct);
var data = new PlcTagRequest("number", "D2", PlcDataType.Int32);
var values = await client.ReadManyAsync([data, new("output", "Y1.0", PlcDataType.Bool)], ct);
if (!values.IsGood || !Equals(values.Results[0].Value, 0x12345678) || !Equals(values.Results[1].Value, true))
    throw new InvalidDataException("AS mapping mismatch.");
Console.WriteLine($"AS228T-A D2 = {values.Results[0].Value:X8}, Y1.0 = {values.Results[1].Value}");
await client.DisconnectAsync(ct);

await using var ah = new ModbusTcpClient(new("127.0.0.1", port), 1, new DeltaModbusProfile(DeltaModel.AhCpu510En));
await ah.ConnectAsync(ct);
var high = data with { Address = "D32000" };
var write = await ah.WriteAsync(high, -42, ct);
if (!write.IsSuccess) throw new IOException($"Write outcome {write.Outcome}");
var back = (await ah.ReadAsync<int>(high, ct)).GetValueOrThrow();
if (back != -42) throw new InvalidDataException("AH read-back mismatch.");
Console.WriteLine($"AHCPU510-EN D32000 = {back}");
