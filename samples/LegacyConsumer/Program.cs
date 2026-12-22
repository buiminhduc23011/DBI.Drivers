using DBI.Drivers.Delta.PLC;
using DBI.Drivers.Modbus.RTU;
using DBI.Drivers.Omron;
using DBI.Drivers.Omron.DataTypes;
using DBI.Drivers.Siemens;

var pdu = new ModbusRTUMessage().ReadHoldingRegisters(1, DeltaAddressMap.GetDAddress(0), 1);
if (pdu[2] != 0x10 || pdu[3] != 0 || !ModbusRTUMessage.VerifyCrc(pdu)
    || OmronAddressMap.GetWordAreaCode(OmronMemoryArea.DM) != 0x82
    || OmronAddressMap.GetWireAddress(OmronMemoryArea.CNT, 1) != 0x8001
    || PlcTsap.Normalize("10.00") != "1000")
    throw new InvalidOperationException("Legacy driver behavior changed.");
Console.WriteLine("Legacy consumer OK");
