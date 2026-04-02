using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DBI.Drivers.Delta.PLC
{
    /// <summary>
    /// Kiểu kết nối PLC Delta qua Modbus
    /// </summary>
    public enum DeltaConnectionType
    {
        TcpDVP,    // Modbus TCP/IP
        TcpAS,
        Rtu,    // Modbus RTU (qua RS485/RS232)
        Ascii   // Modbus ASCII (serial)
    }
}
