using System;
using System.IO.Ports;
using System.Threading;
using DBI.Drivers.Modbus.Comm;
using DBI.Drivers.Modbus.DataTypes;
using DBI.Drivers.Modbus.Exceptions;

namespace DBI.Drivers.Modbus.ASCII
{
    /// <summary>
    /// Modbus ASCII Master — implement IUnifiedModbusMaster (ushort-based registers).
    /// Sử dụng composition: giữ instance ModbusASCIIMessage thay vì kế thừa.
    /// </summary>
    public class ModbusASCIIMaster : IUnifiedModbusMaster, IDisposable
    {
        private readonly ModbusASCIIMessage _messageBuilder;
        private ModbusSerialPortAdapter? _adapter;
        private bool _disposed = false;

        public ModbusASCIIMaster(string portName, int baudRate, int dataBits, StopBits stopBits, Parity parity,
                                  int readTimeoutMs = 500)
        {
            var sp = new SerialPort(portName, baudRate, parity, dataBits, stopBits)
            {
                ReadTimeout = readTimeoutMs,
                WriteTimeout = readTimeoutMs
            };
            _adapter = new ModbusSerialPortAdapter(sp);
            _messageBuilder = new ModbusASCIIMessage();
        }

        public ModbusASCIIMaster(SerialPort sp, int readTimeoutMs = 500)
        {
            sp.ReadTimeout = readTimeoutMs;
            sp.WriteTimeout = readTimeoutMs;
            _adapter = new ModbusSerialPortAdapter(sp);
            _messageBuilder = new ModbusASCIIMessage();
        }

        public ModbusASCIIMaster(SerialPort sp, ModbusConnectionOptions options) : this(sp, options?.ResponseTimeoutMs ?? throw new ArgumentNullException(nameof(options)))
        {
            options.Apply(sp);
            _adapter!.Options = options;
        }

        public ModbusASCIIMaster(ModbusSerialPortAdapter adapter, ModbusConnectionOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            options.Validate();
            _adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
            _adapter.Options = options;
            _messageBuilder = new ModbusASCIIMessage();
        }

        public event EventHandler<ModbusTrafficEventArgs>? Traffic
        {
            add => _adapter!.Traffic += value;
            remove => _adapter!.Traffic -= value;
        }

        public void Connect()
        {
            if (_adapter == null) throw new InvalidOperationException("Modbus SerialPort Adapter is null");
            _adapter.Connect();
        }

        public void Disconnect() => _adapter?.Close();

        public bool IsConnected => _adapter != null && _adapter.IsOpen;

        /// <summary>
        /// Helper: convert byte[] sang ushort[] (big-endian).
        /// </summary>
        private static ushort[] BytesToUshorts(byte[] data)
        {
            ushort[] result = new ushort[data.Length / 2];
            for (int i = 0; i < result.Length; i++)
                result[i] = (ushort)((data[2 * i] << 8) | data[2 * i + 1]);
            return result;
        }

        /// <summary>
        /// Helper: convert ushort[] sang byte[] (big-endian).
        /// </summary>
        private static byte[] UshortsToBytes(ushort[] values)
        {
            byte[] raw = new byte[values.Length * 2];
            for (int i = 0; i < values.Length; i++)
            {
                raw[2 * i]     = (byte)(values[i] >> 8);
                raw[2 * i + 1] = (byte)(values[i] & 0xFF);
            }
            return raw;
        }

        /// <summary>
        /// Gửi ASCII frame và nhận response. Throw nếu không nhận được phản hồi.
        /// </summary>
        private byte[] SendAndReceive(string frame)
        {
            _adapter!.WriteLine(frame);

            string? buffReceiver = _adapter.ReadLine();
            if (string.IsNullOrEmpty(buffReceiver))
                throw new ModbusNoResponseException($"Không nhận được phản hồi. Frame: {frame}");

            return DecodeResponse(frame, buffReceiver);
        }

        public byte[] TransactPdu(byte unitId, byte[] pdu, bool expectResponse = true)
        {
            if (pdu.Length is < 1 or > 253) throw new ArgumentException("Invalid PDU length", nameof(pdu));
            byte[] data = [unitId, .. pdu];
            int sum = 0;
            foreach (byte b in data) sum += b;
            string text = $":{Convert.ToHexString(data)}{unchecked((byte)-sum):X2}\r\n";
            var response = TransactAdu(System.Text.Encoding.ASCII.GetBytes(text), expectResponse);
            return expectResponse ? Convert.FromHexString(System.Text.Encoding.ASCII.GetString(response, 3, response.Length - 7)) : [];
        }

        public byte[] TransactAdu(byte[] adu, bool expectResponse = true)
        {
            string request = System.Text.Encoding.ASCII.GetString(adu);
            if (adu.Length is < 9 or > 513 || !request.StartsWith(':') || !request.EndsWith("\r\n", StringComparison.Ordinal))
                throw new ArgumentException("Invalid ASCII frame", nameof(adu));
            byte[] bytes = Convert.FromHexString(request[1..^2]);
            int sum = 0;
            foreach (byte b in bytes) sum += b;
            if ((sum & 255) != 0) throw new ArgumentException("Invalid ASCII LRC", nameof(adu));
            if (expectResponse) _adapter!.Write(adu, 0, adu.Length);
            else _adapter!.WriteWithoutResponse(adu);
            if (!expectResponse)
            {
                Thread.Sleep(_adapter.Options.InterFrameDelayMs);
                return [];
            }
            string response = (_adapter.ReadLine() ?? throw new ModbusNoResponseException("ASCII response timeout")) + "\n";
            DecodeResponse(request, response);
            return System.Text.Encoding.ASCII.GetBytes(response);
        }

        public static byte[] DecodeResponse(string request, string response)
        {
            static byte[] Parse(string frame)
            {
                frame = frame.TrimEnd('\r', '\n');
                if (!frame.StartsWith(':') || frame.Length < 7 || frame.Length % 2 != 1)
                    throw new ModbusInvalidResponseException("Invalid ASCII frame");
                try { return Convert.FromHexString(frame[1..]); }
                catch (FormatException) { throw new ModbusInvalidResponseException("Invalid ASCII hex"); }
            }
            byte[] sent = Parse(request);
            byte[] received = Parse(response);
            int sum = 0;
            foreach (byte b in received) sum += b;
            if ((sum & 0xff) != 0) throw new ModbusInvalidResponseException("ASCII LRC mismatch");
            if (received[0] != sent[0]) throw new ModbusInvalidResponseException("Unit ID mismatch");
            if (received[1] == (sent[1] | 0x80))
            {
                if (received.Length != 4) throw new ModbusInvalidResponseException("Invalid exception length");
                throw new ModbusProtocolException(sent[1], received[2]);
            }
            if (received[1] != sent[1]) throw new ModbusInvalidResponseException("Function mismatch");
            if (sent[1] is >= 1 and <= 4)
            {
                if (sent.Length < 7) throw new ModbusInvalidResponseException("Invalid request");
                int quantity = (sent[4] << 8) | sent[5];
                int expected = sent[1] <= 2 ? (quantity + 7) / 8 : quantity * 2;
                if (received.Length != expected + 4 || received[2] != expected)
                    throw new ModbusInvalidResponseException("Byte count or length mismatch");
            }
            else if (sent[1] is 5 or 6 or 15 or 16)
            {
                if (received.Length != 7 || sent.Length < 7 || !received.AsSpan(2, 4).SequenceEqual(sent.AsSpan(2, 4)))
                    throw new ModbusInvalidResponseException("Write response mismatch");
            }
            return received;
        }

        // ================== IUnifiedModbusMaster ==================

        public ushort[] ReadHoldingRegisters(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            ValidateRange(startAddress, numberOfPoints, 125);
            var resp = SendAndReceive(_messageBuilder.ReadHoldingRegistersMessage(slaveId, startAddress, numberOfPoints));
            if (resp.Length < 3)
                throw new ModbusInvalidResponseException($"ReadHoldingRegisters: response quá ngắn ({resp.Length} bytes)");
            byte[] data = new byte[resp[2]];
            Array.Copy(resp, 3, data, 0, data.Length);
            return BytesToUshorts(data);
        }

        public ushort[] ReadInputRegisters(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            ValidateRange(startAddress, numberOfPoints, 125);
            var resp = SendAndReceive(_messageBuilder.ReadInputRegistersMessage(slaveId, startAddress, numberOfPoints));
            if (resp.Length < 3)
                throw new ModbusInvalidResponseException($"ReadInputRegisters: response quá ngắn ({resp.Length} bytes)");
            byte[] data = new byte[resp[2]];
            Array.Copy(resp, 3, data, 0, data.Length);
            return BytesToUshorts(data);
        }

        public bool[] ReadCoils(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            ValidateRange(startAddress, numberOfPoints, 2000);
            var resp = SendAndReceive(_messageBuilder.ReadCoilStatusMessage(slaveId, startAddress, numberOfPoints));
            if (resp.Length < 3)
                throw new ModbusInvalidResponseException($"ReadCoils: response quá ngắn ({resp.Length} bytes)");
            byte[] data = new byte[resp[2]];
            Array.Copy(resp, 3, data, 0, data.Length);
            return Bit.ToArray(data)[..numberOfPoints];
        }

        public bool[] ReadDiscreteInputs(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            ValidateRange(startAddress, numberOfPoints, 2000);
            var resp = SendAndReceive(_messageBuilder.ReadInputStatusMessage(slaveId, startAddress, numberOfPoints));
            if (resp.Length < 3)
                throw new ModbusInvalidResponseException($"ReadDiscreteInputs: response quá ngắn ({resp.Length} bytes)");
            byte[] data = new byte[resp[2]];
            Array.Copy(resp, 3, data, 0, data.Length);
            return Bit.ToArray(data)[..numberOfPoints];
        }

        public void WriteSingleRegister(byte slaveId, uint address, ushort value)
        {
            ValidateRange(address, 1, 1);
            byte[] raw = UshortsToBytes(new ushort[] { value });
            SendAndReceive(_messageBuilder.WriteSingleRegisterMessage(slaveId, address, raw));
        }

        public void WriteMultipleRegisters(byte slaveId, uint startAddress, ushort[] values)
        {
            ArgumentNullException.ThrowIfNull(values);
            ValidateRange(startAddress, values.Length, 123);
            byte[] raw = UshortsToBytes(values);
            SendAndReceive(_messageBuilder.WriteMultipleRegistersMessage(slaveId, startAddress, raw));
        }

        public void WriteSingleCoil(byte slaveId, uint address, bool value)
        {
            ValidateRange(address, 1, 1);
            SendAndReceive(_messageBuilder.WriteSingleCoilMessage(slaveId, address, value));
        }

        public void WriteMultipleCoils(byte slaveId, uint startAddress, bool[] values)
        {
            ArgumentNullException.ThrowIfNull(values);
            ValidateRange(startAddress, values.Length, 1968);
            byte[] raw = Bit.ToByteArray(values);
            SendAndReceive(_messageBuilder.WriteMultipleCoilsMessage(slaveId, startAddress, raw, values.Length));
        }

        private static void ValidateRange(uint address, int count, int maximum)
        {
            if (address > 65535 || count < 1 || count > maximum || address + (long)count > 65536)
                throw new ArgumentOutOfRangeException(nameof(address));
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
                _adapter?.Dispose();
            _disposed = true;
        }
    }
}
