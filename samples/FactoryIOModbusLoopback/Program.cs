using DBI.Drivers.Core;
using DBI.Drivers.FactoryIO.Modbus;
using DBI.Drivers.Modbus.Profiles;
using DBI.Drivers.Modbus.Server;
using DBI.Drivers.Modbus.TCP;

using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(10));
var ct = guard.Token;
// Scene in Server mode. A controller reads sensors and writes actuators.
var map = new FactoryIOMapping(new(ModbusArea.DiscreteInput, 10, 8), new(ModbusArea.Coil, 20, 8),
    new(ModbusArea.InputRegister, 30, 4), new(ModbusArea.HoldingRegister, 40, 4), Scale: 100);
var store = new ModbusStore();
store.TryWrite(ModbusTable.DiscreteInputs, 10, [1]);
store.TryWrite(ModbusTable.InputRegisters, 30, [314]);
await using (var simulator = new ModbusTcpServer(store))
{
    await simulator.StartAsync(ct);
    await using var plc = new ModbusTcpClient(new("127.0.0.1", simulator.LocalEndpoint!.Port), 1,
        new FactoryIOModbusProfile(map));
    await plc.ConnectAsync(ct);
    var read = await plc.ReadManyAsync([new("eye", "DI0", PlcDataType.Bool), new("level", "AI0", PlcDataType.UInt16)], ct);
    var level = map.DecodeReal((ushort)read.Results[1].GetValueOrThrow());
    var write = await plc.WriteAsync(new("belt", "DO0", PlcDataType.Bool), (bool)read.Results[0].GetValueOrThrow(), ct);
    if (!write.IsSuccess || store.Snapshot().Coils[20] != 1 || level != 3.14m) throw new IOException();
    Console.WriteLine($"Scene as server, level = {level}, belt = on");
}

// Scene in Client mode. The controller now exposes a local process image.
var image = new FactoryIOProcessImage(map with
{
    DigitalInputs = new(ModbusArea.Coil, 10, 8),
    RegisterInputs = new(ModbusArea.HoldingRegister, 30, 4)
});
image.SetRegisterOutput(0, map.EncodeReal(2.50m));
await using var server = new ModbusTcpServer(image);
await server.StartAsync(ct);
using var scene = new ModbusTCPMaster("127.0.0.1", server.LocalEndpoint!.Port);
scene.Connect();
scene.WriteSingleCoil(1, 10, true);
decimal speed = map.DecodeReal(scene.ReadHoldingRegisters(1, 40, 1)[0]);
if (image.Snapshot().DigitalInputs[0] != true || speed != 2.50m) throw new IOException();
Console.WriteLine($"Scene as client, sensor = on, speed = {speed}");
