using System;

namespace DBI.Drivers.Modbus.Comm
{
    /// <summary>
    /// Transport layer interface cho Modbus — tách biệt protocol logic khỏi I/O cụ thể.
    /// Cả TCP (ModbusEthernetAdapter) và Serial (ModbusSerialPortAdapter) đều implement interface này
    /// để các Master class có thể hoạt động độc lập với transport bên dưới.
    /// </summary>
    public interface IModbusTransport : IDisposable
    {
        /// <summary>Mở kết nối.</summary>
        void Connect();

        /// <summary>Đóng kết nối.</summary>
        void Close();

        /// <summary>Gửi dữ liệu.</summary>
        void Write(byte[] data, int offset, int size);

        /// <summary>Đọc dữ liệu phản hồi.</summary>
        byte[] Read();

        /// <summary>Trạng thái kết nối hiện tại.</summary>
        bool IsConnected { get; }
    }
}
