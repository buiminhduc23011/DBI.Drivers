using DBI.Drivers.Modbus.Server;
using DBI.Drivers.Modbus.TCP;

var store = new ModbusStore();
store.TryWrite(ModbusTable.DiscreteInputs, 0, [1]);
await using var server = new ModbusTcpServer(store);
await server.StartAsync();
using var master = new ModbusTCPMaster("127.0.0.1", server.LocalEndpoint!.Port);
master.Connect();
bool sensor = master.ReadDiscreteInputs(1, 0, 1)[0];
master.WriteSingleCoil(1, 5, sensor);
master.WriteMultipleRegisters(1, 1, [10, 258]);
var words = master.ReadHoldingRegisters(1, 1, 2);
if (!master.ReadCoils(1, 5, 1)[0] || words[0] != 10 || words[1] != 258)
    throw new InvalidDataException("Read-back failed.");
Console.WriteLine($"Coil 5 = {sensor}, HR1 = {words[0]}, HR2 = {words[1]}");
master.Disconnect();
await server.StopAsync();

// RTU over simulated serial bursts using explicit inter-frame silence.
var timing = new ModbusRtuOptions(1, 19200);
var receiver = new ModbusRtuSlave(store, timing).CreateReceiver();
receiver.Receive(Convert.FromHexString("00060001ABCD677E"), timing.InterFrame);
if (receiver.Flush(timing.InterFrame) != null) throw new InvalidDataException("Unexpected broadcast reply.");
if (store.Snapshot().HoldingRegisters[1] != 0xABCD) throw new InvalidDataException("RTU write failed.");
Console.WriteLine("RTU broadcast applied without a response.");
