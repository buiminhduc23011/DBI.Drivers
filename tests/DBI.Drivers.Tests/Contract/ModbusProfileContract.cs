using DBI.Drivers.Core;
using DBI.Drivers.Modbus.Profiles;

namespace DBI.Drivers.Tests.Contract;

public sealed class ModbusProfileContract : PlcClientContract
{
    protected override IPlcClient Create(PlcConnectionOptions options, PlcSessionServices? services = null)
        => new ModbusTcpClient(options, 17, new ModbusPduProfile(WordOrder.HighFirst), services);
    protected override PlcTagRequest Tag => new("d", "HR10", PlcDataType.UInt16);
    protected override string Read => "0001 0000 0006 11 03000A0001";
    protected override string Success => "0001 0000 0005 11 03021995";
    protected override string Write => "0001 0000 0006 11 06000A1995";
    protected override string Ack => Write;
    protected override string Error => "0001 0000 0003 11 8302";
    protected override uint NativeCode => 2;
    protected override string At(string frame, int sequence) => sequence.ToString("X4") + frame[4..];
}
