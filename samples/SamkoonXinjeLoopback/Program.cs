using DBI.Drivers.Core;
using DBI.Drivers.Modbus.Profiles;
using DBI.Drivers.Modbus.Server;

using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
var ct = stop.Token;
var store = new ModbusStore(40000, 128, 50000, 0);
await using var server = new ModbusTcpServer(store);
await server.StartAsync(ct);
var connection = new PlcConnectionOptions("127.0.0.1", server.LocalEndpoint!.Port);

await CheckAsync(new SamkoonModbusProfile(SamkoonModel.FAs32MtAcE), 40100, 30010);
await CheckAsync(new XinjeModbusProfile(XinjeModel.XD3E), 100, 10);

async Task CheckAsync(IModbusProfile profile, int d100, int m10)
{
    await using var client = new ModbusTcpClient(connection, 1, profile);
    await client.ConnectAsync(ct);
    var value = new PlcTagRequest("value", "D100", PlcDataType.UInt32);
    var flag = new PlcTagRequest("flag", "M10", PlcDataType.Bool);
    if (!(await client.WriteAsync(value, 0x12345678u, ct)).IsSuccess ||
        !(await client.WriteAsync(flag, true, ct)).IsSuccess)
        throw new IOException("Check the write outcome before retrying.");

    var image = store.Snapshot();
    var batch = await client.ReadManyAsync([value, flag], ct);
    if (image.HoldingRegisters[d100] != 0x5678 || image.HoldingRegisters[d100 + 1] != 0x1234 ||
        image.Coils[m10] != 1 || batch.Results[0].GetValueOrThrow() is not 0x12345678u ||
        batch.Results[1].GetValueOrThrow() is not true)
        throw new InvalidDataException("Unexpected address or value.");
    Console.WriteLine($"{profile.GetType().Name}  D100 = HR{d100} (0x12345678), M10 = CO{m10} (true)");
}
