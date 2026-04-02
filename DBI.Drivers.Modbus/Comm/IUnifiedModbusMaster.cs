using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DBI.Drivers.Modbus.Comm
{
    public interface IUnifiedModbusMaster
    {
        ushort[] ReadHoldingRegisters(byte slaveId, uint startAddress, ushort numberOfPoints);
        ushort[] ReadInputRegisters(byte slaveId, uint startAddress, ushort numberOfPoints);

        void WriteSingleRegister(byte slaveId, uint address, ushort value);
        void WriteMultipleRegisters(byte slaveId, uint startAddress, ushort[] values);

        bool[] ReadDiscreteInputs(byte slaveId, uint startAddress, ushort numberOfPoints);
        bool[] ReadCoils(byte slaveId, uint startAddress, ushort numberOfPoints);
        void WriteSingleCoil(byte slaveId, uint address, bool value);
        void WriteMultipleCoils(byte slaveId, uint startAddress, bool[] values);

        void Connect();
        void Disconnect();
        bool IsConnected { get; }
    }
}
