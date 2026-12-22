using System;
using System.IO;
using System.Net.Sockets;

namespace DBI.Drivers.Modbus.Exceptions
{
    /// <summary>
    /// Phân loại lỗi transport/session (cần reconnect) vs lỗi mềm (địa chỉ, cấu hình, PLC exception).
    /// </summary>
    public static class ModbusSessionErrors
    {
        public static bool IsSessionError(Exception ex)
        {
            if (ex is ModbusInvalidResponseException
                or ModbusNoResponseException
                or IOException
                or SocketException
                or TimeoutException
                or ObjectDisposedException)
            {
                return true;
            }

            return ex is InvalidOperationException
                && ex.Message.Contains("Chưa kết nối", StringComparison.OrdinalIgnoreCase);
        }
    }
}
