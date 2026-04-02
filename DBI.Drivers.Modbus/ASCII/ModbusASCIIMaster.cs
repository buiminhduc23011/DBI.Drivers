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

            string payload = buffReceiver.Substring(1, buffReceiver.Length - 2);
            byte[] data = Conversion.HexToBytes(payload);

            if (buffReceiver.Length == 10) _messageBuilder.ModbusExcetion(data);
            return data;
        }

        // ================== IUnifiedModbusMaster ==================

        public ushort[] ReadHoldingRegisters(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            var resp = SendAndReceive(_messageBuilder.ReadHoldingRegistersMessage(slaveId, startAddress, numberOfPoints));
            if (resp.Length < 3)
                throw new ModbusInvalidResponseException($"ReadHoldingRegisters: response quá ngắn ({resp.Length} bytes)");
            byte[] data = new byte[resp[2]];
            Array.Copy(resp, 3, data, 0, data.Length);
            return BytesToUshorts(data);
        }

        public ushort[] ReadInputRegisters(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            var resp = SendAndReceive(_messageBuilder.ReadInputRegistersMessage(slaveId, startAddress, numberOfPoints));
            if (resp.Length < 3)
                throw new ModbusInvalidResponseException($"ReadInputRegisters: response quá ngắn ({resp.Length} bytes)");
            byte[] data = new byte[resp[2]];
            Array.Copy(resp, 3, data, 0, data.Length);
            return BytesToUshorts(data);
        }

        public bool[] ReadCoils(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            var resp = SendAndReceive(_messageBuilder.ReadCoilStatusMessage(slaveId, startAddress, numberOfPoints));
            if (resp.Length < 3)
                throw new ModbusInvalidResponseException($"ReadCoils: response quá ngắn ({resp.Length} bytes)");
            byte[] data = new byte[resp[2]];
            Array.Copy(resp, 3, data, 0, data.Length);
            return Bit.ToArray(data);
        }

        public bool[] ReadDiscreteInputs(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            var resp = SendAndReceive(_messageBuilder.ReadInputStatusMessage(slaveId, startAddress, numberOfPoints));
            if (resp.Length < 3)
                throw new ModbusInvalidResponseException($"ReadDiscreteInputs: response quá ngắn ({resp.Length} bytes)");
            byte[] data = new byte[resp[2]];
            Array.Copy(resp, 3, data, 0, data.Length);
            return Bit.ToArray(data);
        }

        public void WriteSingleRegister(byte slaveId, uint address, ushort value)
        {
            byte[] raw = UshortsToBytes(new ushort[] { value });
            SendAndReceive(_messageBuilder.WriteSingleRegisterMessage(slaveId, address, raw));
        }

        public void WriteMultipleRegisters(byte slaveId, uint startAddress, ushort[] values)
        {
            byte[] raw = UshortsToBytes(values);
            SendAndReceive(_messageBuilder.WriteMultipleRegistersMessage(slaveId, startAddress, raw));
        }

        public void WriteSingleCoil(byte slaveId, uint address, bool value)
        {
            SendAndReceive(_messageBuilder.WriteSingleCoilMessage(slaveId, address, value));
        }

        public void WriteMultipleCoils(byte slaveId, uint startAddress, bool[] values)
        {
            byte[] raw = Bit.ToByteArray(values);
            SendAndReceive(_messageBuilder.WriteMultipleCoilsMessage(slaveId, startAddress, raw, values.Length));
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
