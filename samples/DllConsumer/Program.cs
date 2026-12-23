using DBI.Drivers.Core;
using DBI.Drivers.FactoryIO;
using DBI.Drivers.FactoryIO.Modbus;
using DBI.Drivers.Mitsubishi;
using DBI.Drivers.Modbus.Profiles;
using DBI.Drivers.Modbus.Server;
using Samples;

// Verify a small, isolated data flow. All three peers are local and memory-backed.
using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
var ct = limit.Token;
await using var factory = new FactoryIOPeer(4);
await using var scene = new FactoryIOClient(new() { Connection = new("127.0.0.1", factory.Port) });
await scene.ConnectAsync(ct);
var eye = scene.Tags.Single(t => t.Id == "in").Request();
var conveyor = scene.Tags.Single(t => t.Id == "out").Request();
var initial = await scene.ReadManyAsync([eye, conveyor], ct);
bool sensor = (bool)initial.Results[0].GetValueOrThrow();
if (!sensor || (bool)initial.Results[1].GetValueOrThrow()) throw new InvalidDataException("Initial scene");

await using var cpu = new Fx5uSimulator();
await using var controller = new MitsubishiClient(new(new("127.0.0.1", cpu.Port)));
await controller.ConnectAsync(ct);
var command = new PlcTagRequest("run", "M101", PlcDataType.Bool);
var write = await controller.WriteAsync(command, sensor, ct);
if (!write.IsSuccess) throw new IOException($"MC outcome {write.Outcome}");
bool run = (await controller.ReadAsync<bool>(command, ct)).GetValueOrThrow();
var motor = await scene.WriteAsync(conveyor, run, ct);
if (!motor.IsSuccess) throw new IOException($"Scene outcome {motor.Outcome}");
var final = await scene.ReadManyAsync([eye, conveyor], ct);
if (!factory.Motor || !(bool)final.Results[1].GetValueOrThrow() || factory.Writes != 1 || cpu.Requests.Count != 2)
    throw new InvalidDataException("MC to Factory I/O mismatch.");

var map = new FactoryIOMapping(new(ModbusArea.DiscreteInput, 10, 8), new(ModbusArea.Coil, 20, 8),
    new(ModbusArea.InputRegister, 30, 4), new(ModbusArea.HoldingRegister, 40, 4), Scale: 100);
var store = new ModbusStore();
await using var server = new ModbusTcpServer(store);
await server.StartAsync(ct);
await using var registers = new ModbusTcpClient(new("127.0.0.1", server.LocalEndpoint!.Port), 1,
    new FactoryIOModbusProfile(map));
await registers.ConnectAsync(ct);
var speed = new PlcTagRequest("speed", "AO0", PlcDataType.UInt16);
var update = await registers.WriteAsync(speed, map.EncodeReal(run ? 2.5m : 0m), ct);
if (!update.IsSuccess || store.Snapshot().HoldingRegisters[40] != 250) throw new InvalidDataException("Modbus output");
Console.WriteLine("DLL consumer OK. Factory I/O sensor -> FX5U M101 -> conveyor on, AO0 = 2.5.");
if (args.Length == 1) BundleProbe.Verify(args[0]);
