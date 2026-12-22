using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.Modbus.Profiles;

namespace DBI.Drivers.Tests.Contract;

public sealed class ModbusRtuContract : PlcClientContract
{
    protected override IPlcClient Create(PlcConnectionOptions options, PlcSessionServices? services = null)
        => new ModbusSerialClient(OmronHostLinkContract.SimulatedSerial(options), 1,
            new ModbusPduProfile(WordOrder.LowFirst), ModbusSerialMode.Rtu, 9600, services);
    protected override PlcTagRequest Tag => new("d", "HR4096", PlcDataType.UInt16);
    protected override string Read => "01031000000180CA";
    protected override string Success => "010302199573BB";
    protected override string Write => "01061000199546F5";
    protected override string Ack => Write;
    protected override string Error => "018302C0F1";
    protected override uint NativeCode => 2;
}

public sealed class ModbusAsciiContract : PlcClientContract
{
    protected override IPlcClient Create(PlcConnectionOptions options, PlcSessionServices? services = null)
        => new ModbusSerialClient(OmronHostLinkContract.SimulatedSerial(options), 1,
            new ModbusPduProfile(WordOrder.LowFirst), ModbusSerialMode.Ascii, 9600, services);
    internal static string Line(string value) => Convert.ToHexString(Encoding.ASCII.GetBytes(value + "\r\n"));
    protected override PlcTagRequest Tag => new("d", "HR4096", PlcDataType.UInt16);
    protected override string Read => Line(":010310000001EB");
    protected override string Success => Line(":01030219954C");
    protected override string Write => Line(":0106100019953B");
    protected override string Ack => Write;
    protected override string Error => Line(":0183027A");
    protected override uint NativeCode => 2;
}
