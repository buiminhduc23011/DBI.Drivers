using DBI.Drivers.Delta.PLC;
using DBI.Drivers.Modbus.RTU;
using DBI.Drivers.Omron;
using DBI.Drivers.Omron.DataTypes;
using DBI.Drivers.Omron.TCP;
using DBI.Drivers.Modbus.Exceptions;
using DBI.Drivers.Siemens;

var pdu = new ModbusRTUMessage().ReadHoldingRegisters(1, DeltaAddressMap.GetDAddress(0), 1);
if (pdu[2] != 0x10 || pdu[3] != 0 || !ModbusRTUMessage.VerifyCrc(pdu)
    || OmronAddressMap.GetWordAreaCode(OmronMemoryArea.DM) != 0x82
    || OmronAddressMap.GetWireAddress(OmronMemoryArea.CNT, 1) != 0x8001
    || PlcTsap.Normalize("10.00") != "1000"
    || ModbusSessionErrors.IsSessionError(new ModbusProtocolException(3, 2))
    || FinsMessage.ParseNodeAddressResponse(Convert.FromHexString(
        "46494E530000001000000001000000000000000B00000016")) != (22, 11)
    || PlcConverters.ResolveAddress("VD100") != "DB1.DBD100")
    throw new InvalidOperationException("Legacy driver behavior changed.");
using var delta = new DeltaClient("127.0.0.1", 1, DeltaConnectionType.TcpAS);
using var omron = new OmronClient("127.0.0.1");
if (delta.IsConnected || omron.IsConnected || delta.AutoReconnect || omron.AutoReconnect)
    throw new InvalidOperationException("Unexpected connection defaults.");
Console.WriteLine("Legacy consumer OK");
