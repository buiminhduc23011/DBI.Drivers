using DBI.Drivers.Core;
using DBI.Drivers.Modbus.Profiles;
using DBI.Drivers.Modbus.Server;

// The simulated PLC application exposes two holding registers and one coil.
var profile = new FujiSphModbusProfile(FujiSphEthernet.Np1LEt1, 7, WordOrder.HighFirst,
    new("Speed", ModbusArea.HoldingRegister, 100, 2, Writable: true),
    new("Enable", ModbusArea.Coil, 33, 1, Writable: true));
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
var ct = timeout.Token;
await using var server = new ModbusTcpServer(new ModbusStore(34, 0, 102), new() { UnitId = profile.Station });
await server.StartAsync();
await using var client = new ModbusTcpClient(new("127.0.0.1", server.LocalEndpoint!.Port), profile.Station, profile);
await client.ConnectAsync(ct);
var speed = new PlcTagRequest("speed", "Speed[0]", PlcDataType.Float32);
var enabled = new PlcTagRequest("on", "Enable[0]", PlcDataType.Bool);
if (!(await client.WriteAsync(speed, 12.5f, ct)).IsSuccess ||
    !(await client.WriteAsync(enabled, true, ct)).IsSuccess) throw new InvalidDataException("Check write outcome.");
var values = await client.ReadManyAsync([speed, new("word", "Speed[0]", PlcDataType.UInt16), enabled], ct);
if (values.Results[0].GetValueOrThrow() is not 12.5f || values.Results[1].GetValueOrThrow() is not (ushort)0x4148 ||
    values.Results[2].GetValueOrThrow() is not true) throw new InvalidDataException("Unexpected SPH response.");
Console.WriteLine($"Speed = {values.Results[0].Value}, Enable = {values.Results[2].Value}");
