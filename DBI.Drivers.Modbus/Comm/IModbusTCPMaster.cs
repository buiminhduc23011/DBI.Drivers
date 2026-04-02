using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DBI.Drivers.Modbus.Comm
{
    public interface IModbusTCPMaster
    {
        ushort[] ReadHoldingRegisters(ushort unitId, ushort startAddress, ushort numberOfPoints);
        ushort[] ReadInputRegisters(ushort unitId, ushort startAddress, ushort numberOfPoints);
        void WriteSingleRegister(ushort unitId, ushort address, ushort value);
        void WriteMultipleRegisters(ushort unitId, ushort startAddress, ushort[] values);
        bool[] ReadCoils(ushort unitId, ushort startAddress, ushort numberOfPoints);
        void WriteSingleCoil(ushort unitId, ushort address, bool value);
    }
}
