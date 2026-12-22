using System;
using System.IO.Ports;
using DBI.Drivers.Modbus.Comm;
using DBI.Drivers.Modbus.DataTypes;
using DBI.Drivers.Modbus.Exceptions;

namespace DBI.Drivers.Modbus.RTU
{
    /// <summary>
    /// Modbus RTU Master — giao tiếp với slave qua serial port (RS485/RS232).
    /// RTU dùng binary framing + CRC-16, không có ký tự đặc biệt như ASCII.
    ///
    /// Timing: RTU cần khoảng lặng (silent interval) 3.5 * char time giữa các frame.
    /// Với baud 9600: char time = 1.04ms → silent = ~3.65ms → dùng 5ms.
    /// </summary>
    public class ModbusRTUMaster : IUnifiedModbusMaster, IDisposable
    {
        private readonly ModbusSerialPortAdapter _adapter;
        private readonly ModbusRTUMessage _messageBuilder;
        private readonly int _readTimeoutMs;
        private readonly int _interFrameDelayMs = RTU_INTER_FRAME_DELAY_MS;
        private bool _disposed = false;

        // Số byte tối thiểu của một RTU response: [SlaveId][Func][ByteCount][min1byte][CRC_Lo][CRC_Hi]
        private const int MIN_RESPONSE_BYTES = 5;
        // Khoảng lặng tối thiểu giữa các frame RTU (ms)
        private const int RTU_INTER_FRAME_DELAY_MS = 5;

        public ModbusRTUMaster(string portName, int baudRate, int dataBits = 8,
                               StopBits stopBits = StopBits.One, Parity parity = Parity.None,
                               int readTimeoutMs = 500)
        {
            var sp = new SerialPort(portName, baudRate, parity, dataBits, stopBits)
            {
                ReadTimeout = readTimeoutMs,
                WriteTimeout = readTimeoutMs
            };
            _adapter = new ModbusSerialPortAdapter(sp);
            _messageBuilder = new ModbusRTUMessage();
            _readTimeoutMs = readTimeoutMs;
        }

        public ModbusRTUMaster(SerialPort sp, int readTimeoutMs = 500)
        {
            sp.ReadTimeout = readTimeoutMs;
            sp.WriteTimeout = readTimeoutMs;
            _adapter = new ModbusSerialPortAdapter(sp);
            _messageBuilder = new ModbusRTUMessage();
            _readTimeoutMs = readTimeoutMs;
        }

        public ModbusRTUMaster(SerialPort sp, ModbusConnectionOptions options) : this(sp, options?.ResponseTimeoutMs ?? throw new ArgumentNullException(nameof(options)))
        {
            options.Apply(sp);
            _adapter.Options = options;
            _interFrameDelayMs = options.InterFrameDelayMs;
        }

        public ModbusRTUMaster(ModbusSerialPortAdapter adapter, ModbusConnectionOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            options.Validate();
            _adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
            _adapter.Options = options;
            _messageBuilder = new ModbusRTUMessage();
            _readTimeoutMs = options.ResponseTimeoutMs;
            _interFrameDelayMs = options.InterFrameDelayMs;
        }

        public event EventHandler<ModbusTrafficEventArgs>? Traffic
        {
            add => _adapter!.Traffic += value;
            remove => _adapter!.Traffic -= value;
        }

        public void Connect()
        {
            if (_adapter == null)
                throw new InvalidOperationException("RTU Serial Adapter is null");
            _adapter.Connect();
        }

        public void Disconnect() => _adapter?.Close();

        public bool IsConnected => _adapter != null && _adapter.IsOpen;

        // ====== Private I/O ======

        private byte[] SendAndReceive(byte[] requestFrame, int expectedResponseBytes)
        {
            _adapter.Write(requestFrame, 0, requestFrame.Length);
            // RTU inter-frame delay
            System.Threading.Thread.Sleep(_interFrameDelayMs);

            byte[] response = _adapter.ReadRtuResponse(expectedResponseBytes, _readTimeoutMs);
            if (response.Length < MIN_RESPONSE_BYTES)
                throw new ModbusNoResponseException(
                    $"RTU: nhận {response.Length} bytes, cần ≥{MIN_RESPONSE_BYTES}");

            ValidateResponse(requestFrame, response);

            return response;
        }

        public byte[] TransactPdu(byte unitId, byte[] pdu, bool expectResponse = true)
        {
            if (pdu.Length is < 1 or > 253) throw new ArgumentException("Invalid PDU length", nameof(pdu));
            byte[] frame = [unitId, .. pdu, 0, 0];
            ushort crc = ModbusRTUMessage.ComputeCrc(frame, frame.Length - 2);
            frame[^2] = (byte)crc;
            frame[^1] = (byte)(crc >> 8);
            var response = TransactAdu(frame, expectResponse);
            return expectResponse ? response[1..^2] : [];
        }

        public byte[] TransactAdu(byte[] frame, bool expectResponse = true)
        {
            if (frame.Length is < 4 or > 256 || !ModbusRTUMessage.VerifyCrc(frame))
                throw new ArgumentException("Invalid RTU frame", nameof(frame));
            if (expectResponse) _adapter.Write(frame, 0, frame.Length);
            else _adapter!.WriteWithoutResponse(frame);
            System.Threading.Thread.Sleep(_interFrameDelayMs);
            if (!expectResponse) return [];
            byte[] response = _adapter.ReadDelimitedRtu(_readTimeoutMs);
            ValidateResponse(frame, response);
            return response;
        }

        public static void ValidateResponse(byte[] request, byte[] response)
        {
            if (request.Length < 4 || (request[1] is >= 1 and <= 6 or 15 or 16 && request.Length < 8) || response.Length < 4 || !ModbusRTUMessage.VerifyCrc(response))
                throw new ModbusInvalidResponseException("Invalid RTU length or CRC");
            if (request[0] != response[0]) throw new ModbusInvalidResponseException("Unit ID mismatch");
            if (response[1] == (request[1] | 0x80))
            {
                if (response.Length != 5) throw new ModbusInvalidResponseException("Invalid exception length");
                throw new ModbusProtocolException(request[1], response[2]);
            }
            if (response[1] != request[1]) throw new ModbusInvalidResponseException("Function mismatch");
            if (request[1] is >= 1 and <= 4)
            {
                int quantity = (request[4] << 8) | request[5];
                int count = request[1] <= 2 ? (quantity + 7) / 8 : quantity * 2;
                if (response.Length != count + 5 || response[2] != count)
                    throw new ModbusInvalidResponseException("Byte count or length mismatch");
            }
            else if (request[1] is 5 or 6 or 15 or 16)
            {
                if (response.Length != 8 || !response.AsSpan(2, 4).SequenceEqual(request.AsSpan(2, 4)))
                    throw new ModbusInvalidResponseException("Write response mismatch");
            }
        }

        // ====== IUnifiedModbusMaster implementation ======

        public ushort[] ReadHoldingRegisters(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            ValidateRange(startAddress, numberOfPoints, 125);
            var frame = _messageBuilder.ReadHoldingRegisters(slaveId, (ushort)startAddress, numberOfPoints);
            // Expected: [Addr:1][Func:1][ByteCount:1][Data:2*N][CRC:2]
            int expectedLen = 3 + numberOfPoints * 2 + 2;
            var resp = SendAndReceive(frame, expectedLen);
            return ParseRegisters(resp, numberOfPoints);
        }

        public ushort[] ReadInputRegisters(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            ValidateRange(startAddress, numberOfPoints, 125);
            var frame = _messageBuilder.ReadInputRegisters(slaveId, (ushort)startAddress, numberOfPoints);
            int expectedLen = 3 + numberOfPoints * 2 + 2;
            var resp = SendAndReceive(frame, expectedLen);
            return ParseRegisters(resp, numberOfPoints);
        }

        public bool[] ReadCoils(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            ValidateRange(startAddress, numberOfPoints, 2000);
            var frame = _messageBuilder.ReadCoils(slaveId, (ushort)startAddress, numberOfPoints);
            int byteCount = (numberOfPoints + 7) / 8;
            int expectedLen = 3 + byteCount + 2;
            var resp = SendAndReceive(frame, expectedLen);
            return ParseCoils(resp, numberOfPoints);
        }

        public bool[] ReadDiscreteInputs(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            ValidateRange(startAddress, numberOfPoints, 2000);
            var frame = _messageBuilder.ReadDiscreteInputs(slaveId, (ushort)startAddress, numberOfPoints);
            int byteCount = (numberOfPoints + 7) / 8;
            int expectedLen = 3 + byteCount + 2;
            var resp = SendAndReceive(frame, expectedLen);
            return ParseCoils(resp, numberOfPoints);
        }

        public void WriteSingleRegister(byte slaveId, uint address, ushort value)
        {
            ValidateRange(address, 1, 1);
            var frame = _messageBuilder.WriteSingleRegister(slaveId, (ushort)address, value);
            SendAndReceive(frame, 8); // echo response = 8 bytes
        }

        public void WriteMultipleRegisters(byte slaveId, uint startAddress, ushort[] values)
        {
            ArgumentNullException.ThrowIfNull(values);
            ValidateRange(startAddress, values.Length, 123);
            var frame = _messageBuilder.WriteMultipleRegisters(slaveId, (ushort)startAddress, values);
            SendAndReceive(frame, 8); // response: [Addr][Func][StartHi][StartLo][QuantHi][QuantLo][CRC_Lo][CRC_Hi]
        }

        public void WriteSingleCoil(byte slaveId, uint address, bool value)
        {
            ValidateRange(address, 1, 1);
            var frame = _messageBuilder.WriteSingleCoil(slaveId, (ushort)address, value);
            SendAndReceive(frame, 8);
        }

        public void WriteMultipleCoils(byte slaveId, uint startAddress, bool[] values)
        {
            ArgumentNullException.ThrowIfNull(values);
            ValidateRange(startAddress, values.Length, 1968);
            var frame = _messageBuilder.WriteMultipleCoils(slaveId, (ushort)startAddress, values);
            SendAndReceive(frame, 8);
        }

        // ====== Parsers ======

        private static void ValidateRange(uint address, int count, int maximum)
        {
            if (address > 65535 || count < 1 || count > maximum || address + (long)count > 65536)
                throw new ArgumentOutOfRangeException(nameof(address));
        }

        private static ushort[] ParseRegisters(byte[] response, int count)
        {
            // [Addr:1][Func:1][ByteCount:1][Data:2*count][CRC:2]
            if (response.Length < 3 + count * 2 + 2)
                throw new ModbusInvalidResponseException(
                    $"ParseRegisters: response {response.Length} bytes, cần {3 + count * 2 + 2}");

            ushort[] result = new ushort[count];
            for (int i = 0; i < count; i++)
                result[i] = (ushort)((response[3 + i * 2] << 8) | response[4 + i * 2]);
            return result;
        }

        private static bool[] ParseCoils(byte[] response, int count)
        {
            // [Addr:1][Func:1][ByteCount:1][Data:byteCount][CRC:2]
            if (response.Length < 4)
                throw new ModbusInvalidResponseException("ParseCoils: response quá ngắn");

            bool[] result = new bool[count];
            for (int i = 0; i < count; i++)
            {
                int byteIdx = 3 + (i / 8);
                int bitIdx = i % 8;
                if (byteIdx < response.Length - 2)
                    result[i] = ((response[byteIdx] >> bitIdx) & 0x01) == 1;
            }
            return result;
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
