using DBI.Drivers.Core;
using DBI.Drivers.Modbus.Profiles;

namespace DBI.Drivers.Tests.Contract;

public sealed class FujiSphContract : PlcClientContract
{
    protected override IPlcClient Create(PlcConnectionOptions options, PlcSessionServices? services = null) =>
        new ModbusTcpClient(options, 7, new FujiSphModbusProfile(FujiSphEthernet.Np1LEt1, 7, WordOrder.HighFirst,
            new FujiSphWindow("Command", ModbusArea.HoldingRegister, 100, 4, true)), services);
    protected override PlcTagRequest Tag => new("c", "Command[2]", PlcDataType.UInt16);
    protected override string Read => "0001 0000 0006 07 0300660001";
    protected override string Success => "0001 0000 0005 07 03021995";
    protected override string Write => "0001 0000 0006 07 0600661995";
    protected override string Ack => Write;
    protected override string Error => "0001 0000 0003 07 8302";
    protected override uint NativeCode => 2;
    protected override string At(string frame, int sequence) => sequence.ToString("X4") + frame[4..];
}
