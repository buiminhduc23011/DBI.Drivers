using System;

namespace DBI.Drivers.Modbus.Exceptions
{
    /// <summary>
    /// Exception cơ sở cho các lỗi giao tiếp Modbus.
    /// Thay thế "throw new Exception(...)" trong toàn bộ thư viện.
    /// </summary>
    public class ModbusCommunicationException : Exception
    {
        public ModbusCommunicationException(string message)
            : base(message) { }

        public ModbusCommunicationException(string message, Exception innerException)
            : base(message, innerException) { }
    }

    /// <summary>
    /// Không nhận được response từ slave (timeout / empty response).
    /// </summary>
    public class ModbusNoResponseException : ModbusCommunicationException
    {
        public ModbusNoResponseException(string detail = "")
            : base($"Không nhận được response từ PLC. {detail}".TrimEnd()) { }
    }

    /// <summary>
    /// Response nhận được không hợp lệ (sai length, sai function code, sai transaction ID...).
    /// </summary>
    public class ModbusInvalidResponseException : ModbusCommunicationException
    {
        public ModbusInvalidResponseException(string detail)
            : base($"Response không hợp lệ: {detail}") { }
    }
}
