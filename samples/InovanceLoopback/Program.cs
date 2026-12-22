using DBI.Drivers.Core;
using DBI.Drivers.Modbus.Profiles;
using DBI.Drivers.Modbus.Server;

var store = new ModbusStore(65536, 0, 65536);
await using var server = new ModbusTcpServer(store);
await server.StartAsync();
using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
var ct = stop.Token;
var connection = new PlcConnectionOptions("127.0.0.1", server.LocalEndpoint!.Port);

foreach (var cpu in Enum.GetValues<InovanceModel>())
{
    bool am = cpu is InovanceModel.Am600Cpu1608Tp or InovanceModel.Am610Cpu1608Tp;
    var profile = new InovanceModbusProfile(cpu, am ? WordOrder.HighFirst : WordOrder.Device);
    await using var client = new ModbusTcpClient(connection, 1, profile);
    await client.ConnectAsync(ct);
    var number = new PlcTagRequest("total", am ? "%MW100" : "D100", PlcDataType.Int32);
    var output = new PlcTagRequest("state", am ? "%QX1.0" : "Y10", PlcDataType.Bool);
    if (!(await client.WriteAsync(number, -123456, ct)).IsSuccess ||
        !(await client.WriteAsync(output, true, ct)).IsSuccess)
        throw new IOException("Verify the write outcome before retrying.");
    var result = await client.ReadManyAsync([number, output], ct);
    if (result.Results[0].GetValueOrThrow() is not -123456 || result.Results[1].GetValueOrThrow() is not true)
        throw new InvalidDataException("Inovance read-back mismatch.");
    Console.WriteLine($"{cpu} {number.Address} = {result.Results[0].Value}, {output.Address} = {result.Results[1].Value}");
}
