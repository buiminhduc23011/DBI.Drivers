using System;
using System.IO.Ports;

namespace DBI.Drivers.Modbus.Comm
{
    /// <summary>
    /// Wrapper cho SerialPort dùng trong Modbus ASCII/RTU.
    /// Discard input buffer trước mỗi request để tránh stale data.
    /// </summary>
    public class ModbusSerialPortAdapter : IDisposable
    {
        private const int READ_BUFFER_SIZE = 1024;
        private const int WRITE_BUFFER_SIZE = 1024;

        private SerialPort serialPort;
        private bool _disposed = false;

        public bool IsOpen => serialPort.IsOpen;

        public ModbusSerialPortAdapter(SerialPort serialPort)
        {
            this.serialPort = serialPort ?? throw new ArgumentNullException(nameof(serialPort));
        }

        public void Connect()
        {
            if (this.serialPort.IsOpen) this.serialPort.Close();
            this.serialPort.Open();
        }

        public void Close()
        {
            if (this.serialPort.IsOpen) this.serialPort.Close();
        }

        /// <summary>
        /// Đọc dữ liệu binary từ serial port.
        /// Trả về Array.Empty nếu không đủ bytes tối thiểu.
        /// Minimum threshold là 3 bytes — đủ cho Modbus exception response.
        /// </summary>
        public byte[] Read()
        {
            if (this.serialPort.BytesToRead < 3)
                return Array.Empty<byte>();

            byte[] bufferReceiver = new byte[this.serialPort.BytesToRead];
            this.serialPort.Read(bufferReceiver, 0, bufferReceiver.Length);
            return bufferReceiver;
        }

        /// <summary>
        /// Đọc binary với timeout (dành cho RTU).
        /// Chờ đến khi có đủ bytes hoặc hết timeout.
        /// </summary>
        public byte[] ReadBytes(int expectedBytes, int timeoutMs = 500)
        {
            int elapsed = 0;
            const int POLL_INTERVAL = 5;

            while (elapsed < timeoutMs)
            {
                if (this.serialPort.BytesToRead >= expectedBytes)
                    break;
                System.Threading.Thread.Sleep(POLL_INTERVAL);
                elapsed += POLL_INTERVAL;
            }

            int available = this.serialPort.BytesToRead;
            if (available == 0)
                return Array.Empty<byte>();

            byte[] buffer = new byte[available];
            this.serialPort.Read(buffer, 0, buffer.Length);
            return buffer;
        }

        /// <summary>
        /// Đọc một dòng ASCII (Modbus ASCII dùng ReadLine).
        /// Trả về null nếu không đủ bytes tối thiểu (3 chars cho exception response).
        /// </summary>
        public string? ReadLine()
        {
            if (this.serialPort.BytesToRead < 3)
                return null;

            return this.serialPort.ReadLine();
        }

        /// <summary>
        /// Ghi dữ liệu binary ra serial port.
        /// Discard input buffer trước khi gửi để flush stale responses.
        /// </summary>
        public void Write(byte[] data, int offset, int size)
        {
            if (this.serialPort.IsOpen)
                this.serialPort.DiscardInBuffer();

            this.serialPort.Write(data, offset, size);
        }

        /// <summary>
        /// Ghi một dòng ASCII ra serial port.
        /// Discard input buffer trước khi gửi để flush stale responses.
        /// </summary>
        public void WriteLine(string data)
        {
            if (this.serialPort.IsOpen)
                this.serialPort.DiscardInBuffer();

            this.serialPort.WriteLine(data);
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed) return;
            if (disposing)
            {
                if (serialPort != null)
                {
                    if (serialPort.IsOpen) serialPort.Close();
                    serialPort.Dispose();
                }
            }
            _disposed = true;
        }
    }
}
