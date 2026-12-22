using DBI.Drivers.Core;
using DBI.Drivers.Modbus.Profiles;
using DBI.Drivers.Modbus.Server;

using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
var ct = stop.Token;
await using var server = new ModbusTcpServer(new ModbusStore());
await server.StartAsync(ct);
await using var client = new ModbusTcpClient(new("127.0.0.1", server.LocalEndpoint!.Port), 1,
    new ModbusPduProfile(WordOrder.HighFirst));
await client.ConnectAsync(ct);
var pressure = new PlcTagRequest("pressure", "HR10", PlcDataType.Float32);
var write = await client.WriteAsync(pressure, 12.5f, ct);
if (!write.IsSuccess) throw new IOException(write.Outcome.ToString());
var read = await client.ReadManyAsync([pressure, new("word", "HR10", PlcDataType.UInt16)], ct);
if ((float)read.Results[0].GetValueOrThrow() != 12.5f) throw new InvalidDataException();
Console.WriteLine($"HR10 = {read.Results[1].GetValueOrThrow():X4}, pressure = {read.Results[0].Value}");
