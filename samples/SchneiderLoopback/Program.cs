using DBI.Drivers.Core;
using DBI.Drivers.Modbus.Profiles;
using DBI.Drivers.Modbus.Server;

var store = new ModbusStore(1024, 0, 8000);
await using var server = new ModbusTcpServer(store, new() { UnitId = 255 });
await server.StartAsync();
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
var ct = timeout.Token;
var connection = new PlcConnectionOptions("127.0.0.1", server.LocalEndpoint!.Port);
await using var client = new ModbusTcpClient(connection, 255, new SchneiderModbusProfile(SchneiderCpu.Tm221Ce24R));
await client.ConnectAsync(ct);
var word = new PlcTagRequest("start", "%MW0", PlcDataType.UInt32);
var coil = new PlcTagRequest("flag", "%M0", PlcDataType.Bool);
if (!(await client.WriteAsync(word, 0x12345678u, ct)).IsSuccess || !(await client.WriteAsync(coil, true, ct)).IsSuccess)
    throw new InvalidDataException("Check the write outcome.");
var read = await client.ReadManyAsync([word, new("low", "40001", PlcDataType.UInt16),
    new("high", "400002", PlcDataType.UInt16), new("bit", "00001", PlcDataType.Bool)], ct);
if (read.Results[0].GetValueOrThrow() is not 0x12345678u ||
    read.Results[1].GetValueOrThrow() is not (ushort)0x5678 ||
    read.Results[2].GetValueOrThrow() is not (ushort)0x1234 ||
    read.Results[3].GetValueOrThrow() is not true)
    throw new InvalidDataException("Modicon mapping mismatch.");
Console.WriteLine($"40001 = {read.Results[1].Value:X4}, 400002 = {read.Results[2].Value:X4}, 00001 = {read.Results[3].Value}");
