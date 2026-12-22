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

        public event EventHandler<ModbusTrafficEventArgs>? Traffic;
        internal void ReportTraffic(bool transmit, byte[] frame) =>
            Traffic?.Invoke(this, new ModbusTrafficEventArgs(transmit, frame, DateTimeOffset.UtcNow, TimeSpan.Zero, null));

        internal ModbusConnectionOptions Options { get; set; } = new();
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

        public byte[] ReadRtuResponse(int normalLength, int timeoutMs)
        {
            var bytes = new System.Collections.Generic.List<byte>();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int previousTimeout = serialPort.ReadTimeout;
            try
            {
                int target = normalLength;
                while (bytes.Count < target)
                {
                    int remaining = timeoutMs - (int)watch.ElapsedMilliseconds;
                    if (remaining <= 0) break;
                    serialPort.ReadTimeout = remaining;
                    try { bytes.Add((byte)serialPort.ReadByte()); }
                    catch (TimeoutException) { break; }
                    if (bytes.Count == 2 && (bytes[1] & 0x80) != 0) target = 5;
                }
                var response = bytes.ToArray();
                ReportTraffic(false, response);
                return response;
            }
            finally { serialPort.ReadTimeout = previousTimeout; }
        }

        /// <summary>
        /// Đọc một dòng ASCII (Modbus ASCII dùng ReadLine).
        /// CHỜ byte đầu tiên tới (tối đa ReadTimeout) rồi mới gọi ReadLine — trước đây
        /// trả null ngay khi BytesToRead &lt; 3 (sau WriteLine vừa DiscardInBuffer) nên
        /// mọi lệnh ASCII đều báo NoResponse dù PLC trả lời đúng.
        /// Trả về null nếu hết timeout mà không có dòng hoàn chỉnh.
        /// </summary>
        public virtual string? ReadLine()
        {
            int timeout = this.serialPort.ReadTimeout;
            if (timeout == SerialPort.InfiniteTimeout)
                timeout = 2000;
            if (timeout <= 0)
                timeout = 500;

            int elapsed = 0;
            const int POLL_INTERVAL = 5;
            while (elapsed < timeout)
            {
                if (this.serialPort.BytesToRead > 0)
                {
                    // Đã có byte: chờ nốt newline, nhưng chỉ trong phần thời gian còn lại.
                    int remaining = Math.Max(50, timeout - elapsed);
                    int oldTimeout = this.serialPort.ReadTimeout;
                    this.serialPort.ReadTimeout = remaining;
                    try
                    {
                        string line = this.serialPort.ReadLine();
                        if (Traffic is not null) ReportTraffic(false, serialPort.Encoding.GetBytes(line + serialPort.NewLine));
                        return line;
                    }
                    catch (TimeoutException)
                    {
                        return null;
                    }
                    finally
                    {
                        this.serialPort.ReadTimeout = oldTimeout;
                    }
                }

                System.Threading.Thread.Sleep(POLL_INTERVAL);
                elapsed += POLL_INTERVAL;
            }

            return null;
        }

        /// <summary>
        /// Ghi dữ liệu binary ra serial port.
        /// Discard input buffer trước khi gửi để flush stale responses.
        /// </summary>
        public virtual void Write(byte[] data, int offset, int size) => WriteFrame(data, offset, size, Options.RemoveEcho);

        public virtual void WriteWithoutResponse(byte[] data) => WriteFrame(data, 0, data.Length, false);

        protected virtual void SetRts(bool enabled) => serialPort.RtsEnable = enabled;
        protected virtual void SendBytes(byte[] data, int offset, int size) => serialPort.Write(data, offset, size);
        protected virtual void DrainOutput() => serialPort.BaseStream.Flush();
        protected virtual int ReadEchoByte() => serialPort.ReadByte();

        private void WriteFrame(byte[] data, int offset, int size, bool removeEcho)
        {
            if (this.serialPort.IsOpen)
                this.serialPort.DiscardInBuffer();

            bool toggle = Options.ToggleRtsOnWrite && serialPort.Handshake is not (Handshake.RequestToSend or Handshake.RequestToSendXOnXOff);
            try
            {
                if (toggle)
                {
                    SetRts(true);
                    System.Threading.Thread.Sleep(Options.RtsPreDelayMs);
                }
                SendBytes(data, offset, size);
                if (Traffic is not null) ReportTraffic(true, data.AsSpan(offset, size).ToArray());
                if (toggle)
                {
                    DrainOutput();
                    System.Threading.Thread.Sleep(Options.RtsPostDelayMs);
                }
            }
            finally { if (toggle) SetRts(false); }
            if (removeEcho)
            {
                for (int i = offset; i < offset + size; i++)
                    if (ReadEchoByte() != data[i])
                        throw new DBI.Drivers.Modbus.Exceptions.ModbusInvalidResponseException("Serial echo mismatch");
            }
        }

        /// <summary>
        /// Ghi một dòng ASCII ra serial port.
        /// Discard input buffer trước khi gửi để flush stale responses.
        /// </summary>
        public void WriteLine(string data)
        {
            if (this.serialPort.IsOpen)
                this.serialPort.DiscardInBuffer();

            byte[] bytes = serialPort.Encoding.GetBytes(data + serialPort.NewLine);
            Write(bytes, 0, bytes.Length);
        }

        public virtual byte[] ReadDelimitedRtu(int timeoutMs)
        {
            var frame = new System.Collections.Generic.List<byte>(256);
            int previous = serialPort.ReadTimeout;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int gap = Math.Max(5, (int)Math.Ceiling(38500d / serialPort.BaudRate));
            try
            {
                while (true)
                {
                    int remaining = timeoutMs - (int)watch.ElapsedMilliseconds;
                    if (remaining <= 0) throw new TimeoutException("Incomplete RTU response");
                    serialPort.ReadTimeout = frame.Count == 0 ? remaining : Math.Min(gap, remaining);
                    try { frame.Add((byte)serialPort.ReadByte()); }
                    catch (TimeoutException) when (frame.Count > 0)
                    {
                        byte[] response = frame.ToArray();
                        ReportTraffic(false, response);
                        return response;
                    }
                    if (frame.Count > 256) throw new DBI.Drivers.Modbus.Exceptions.ModbusInvalidResponseException("RTU frame too long");
                }
            }
            finally { serialPort.ReadTimeout = previous; }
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
