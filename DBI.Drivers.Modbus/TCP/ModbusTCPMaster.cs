using DBI.Drivers.Modbus.Comm;
using DBI.Drivers.Modbus.DataTypes;
using DBI.Drivers.Modbus.Exceptions;
using System;
using System.IO;
using System.Net.Sockets;

namespace DBI.Drivers.Modbus.TCP
{
    /// <summary>
    /// Modbus TCP Master — implement IUnifiedModbusMaster qua TCP/IP.
    /// Verify Transaction ID trong MBAP header để phát hiện response lệch.
    /// Mọi PDU nhận qua <see cref="ModbusEthernetAdapter.ReadMbapFrame"/> (framed theo MBAP Length).
    /// Session errors (invalid frame / timeout / IO) → Close socket rồi rethrow.
    /// </summary>
    public class ModbusTCPMaster : IUnifiedModbusMaster, IDisposable
    {
        private readonly ModbusEthernetAdapter _adapter;
        private readonly ModbusTCPMessage _messageBuilder;

        public ModbusTCPMaster(string ipAddress, int port = 502)
        {
            _adapter = new ModbusEthernetAdapter(ipAddress, port);
            _messageBuilder = new ModbusTCPMessage();
        }

        public ModbusTCPMaster(string ipAddress, int port, ModbusConnectionOptions options)
        {
            _adapter = new ModbusEthernetAdapter(ipAddress, port, options);
            _messageBuilder = new ModbusTCPMessage();
        }

        public void Connect()    => _adapter.Connect();
        public void Disconnect() => _adapter.Close();
        public bool IsConnected  => _adapter.IsConnected;
        public void Dispose()    => Disconnect();

        public event EventHandler<ModbusTrafficEventArgs>? Traffic;

        public byte[] TransactPdu(byte unitId, byte[] pdu) => TransactPdu(unitId, pdu, true);

        public byte[] TransactPdu(byte unitId, byte[] pdu, bool expectResponse)
        {
            var response = Transact(_messageBuilder.BuildRaw(unitId, pdu), expectResponse);
            return expectResponse ? response[7..] : [];
        }

        public byte[] TransactAdu(byte[] request) => TransactAdu(request, true);

        public byte[] TransactAdu(byte[] request, bool expectResponse)
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.Length < 8 || request.Length > 260 || request[2] != 0 || request[3] != 0 || ((request[4] << 8) | request[5]) != request.Length - 6)
                throw new ArgumentException("Invalid Modbus TCP ADU", nameof(request));
            return Transact(request, expectResponse);
        }

        public byte[] ReadDeviceIdentification(byte unitId, byte readDeviceIdCode, byte objectId = 0)
        {
            if (readDeviceIdCode is < 1 or > 4) throw new ArgumentOutOfRangeException(nameof(readDeviceIdCode));
            byte[] response = TransactPdu(unitId, [0x2b, 0x0e, readDeviceIdCode, objectId]);
            if (response.Length < 7 || response[1] != 0x0e || response[2] != readDeviceIdCode)
                throw new ModbusInvalidResponseException("Invalid device identification response");
            int offset = 7;
            for (int i = 0; i < response[6]; i++)
            {
                if (offset + 2 > response.Length || offset + 2 + response[offset + 1] > response.Length)
                    throw new ModbusInvalidResponseException("Invalid device identification object");
                offset += 2 + response[offset + 1];
            }
            if (offset != response.Length) throw new ModbusInvalidResponseException("Invalid device identification length");
            return response;
        }

        // ================== READ ==================

        public ushort[] ReadHoldingRegisters(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            ValidateRange(startAddress, numberOfPoints, 125);
            var frame = _messageBuilder.ReadHoldingRegisters(slaveId, (ushort)startAddress, numberOfPoints);
            return ParseRegistersResponse(Transact(frame), numberOfPoints);
        }

        public ushort[] ReadInputRegisters(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            ValidateRange(startAddress, numberOfPoints, 125);
            var frame = _messageBuilder.ReadInputRegisters(slaveId, (ushort)startAddress, numberOfPoints);
            return ParseRegistersResponse(Transact(frame), numberOfPoints);
        }

        public bool[] ReadCoils(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            ValidateRange(startAddress, numberOfPoints, 2000);
            var frame = _messageBuilder.ReadCoils(slaveId, (ushort)startAddress, numberOfPoints);
            return ParseCoilsResponse(Transact(frame), numberOfPoints);
        }

        public bool[] ReadDiscreteInputs(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            ValidateRange(startAddress, numberOfPoints, 2000);
            var frame = _messageBuilder.ReadDiscreteInputs(slaveId, (ushort)startAddress, numberOfPoints);
            return ParseCoilsResponse(Transact(frame), numberOfPoints);
        }

        // ================== WRITE ==================

        public void WriteSingleRegister(byte slaveId, uint address, ushort value)
        {
            ValidateAddress(address);
            var frame = _messageBuilder.WriteSingleRegister(slaveId, (ushort)address, value);
            ValidateWriteResponse(Transact(frame), slaveId, 0x06);
        }

        public void WriteMultipleRegisters(byte slaveId, uint startAddress, ushort[] values)
        {
            ArgumentNullException.ThrowIfNull(values);
            ValidateRange(startAddress, values.Length, 123);
            var frame = _messageBuilder.WriteMultipleRegisters(slaveId, (ushort)startAddress, values);
            ValidateWriteResponse(Transact(frame), slaveId, 0x10);
        }

        public void WriteSingleCoil(byte slaveId, uint address, bool value)
        {
            ValidateAddress(address);
            var frame = _messageBuilder.WriteSingleCoil(slaveId, (ushort)address, value);
            ValidateWriteResponse(Transact(frame), slaveId, 0x05);
        }

        public void WriteMultipleCoils(byte slaveId, uint startAddress, bool[] values)
        {
            ArgumentNullException.ThrowIfNull(values);
            ValidateRange(startAddress, values.Length, 1968);
            var frame = _messageBuilder.WriteMultipleCoils(slaveId, (ushort)startAddress, values);
            ValidateWriteResponse(Transact(frame), slaveId, 0x0F);
        }

        // ================== TRANSPORT ==================

        /// <summary>
        /// Write request then receive one framed MBAP response.
        /// Transport/session failures close the adapter so IsConnected becomes false.
        /// </summary>
        private byte[] Transact(byte[] request, bool expectResponse = true)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                _adapter.Write(request, 0, request.Length);
                Traffic?.Invoke(this, new ModbusTrafficEventArgs(true, request, DateTimeOffset.UtcNow, watch.Elapsed, null));
                if (!expectResponse) return [];
                var response = _adapter.ReadMbapFrame();
                Traffic?.Invoke(this, new ModbusTrafficEventArgs(false, response, DateTimeOffset.UtcNow, watch.Elapsed, null));
                ValidateResponse(request, response);
                return response;
            }
            catch (Exception ex) when (IsSessionError(ex))
            {
                Traffic?.Invoke(this, new ModbusTrafficEventArgs(false, Array.Empty<byte>(), DateTimeOffset.UtcNow, watch.Elapsed, ex));
                _adapter.Close();
                throw;
            }
            catch (ModbusProtocolException ex)
            {
                Traffic?.Invoke(this, new ModbusTrafficEventArgs(false, Array.Empty<byte>(), DateTimeOffset.UtcNow, watch.Elapsed, ex));
                throw;
            }
        }

        private static bool IsSessionError(Exception ex) =>
            ex is ModbusInvalidResponseException
            or ModbusNoResponseException
            or IOException
            or SocketException
            or TimeoutException
            or ObjectDisposedException;

        private static void ValidateResponse(byte[] request, byte[] response)
        {
            if (response.Length < 8) throw new ModbusInvalidResponseException("Response too short");
            if (response[0] != request[0] || response[1] != request[1])
                throw new ModbusInvalidResponseException("Transaction ID mismatch");
            if (response[6] != request[6]) throw new ModbusInvalidResponseException("Unit ID mismatch");
            byte function = request[7];
            if (response[7] == (function | 0x80))
            {
                if (response.Length != 9) throw new ModbusInvalidResponseException("Invalid exception length");
                throw new ModbusProtocolException(function, response[8]);
            }
            if (response[7] != function) throw new ModbusInvalidResponseException("Function mismatch");
            if (function is >= 1 and <= 4)
            {
                if (request.Length != 12) throw new ModbusInvalidResponseException("Invalid read request length");
                int quantity = (request[10] << 8) | request[11];
                int expected = function <= 2 ? (quantity + 7) / 8 : quantity * 2;
                if (response.Length != 9 + expected || response[8] != expected)
                    throw new ModbusInvalidResponseException("Byte count or length mismatch");
            }
            else if (function is 5 or 6 or 15 or 16)
            {
                if (request.Length < 12 || response.Length != 12 || !response.AsSpan(8, 4).SequenceEqual(request.AsSpan(8, 4)))
                    throw new ModbusInvalidResponseException("Write response mismatch");
            }
        }

        private static void ValidateRange(uint address, int count, int maximum)
        {
            ValidateAddress(address);
            if (count < 1 || count > maximum || address + (long)count > 65536)
                throw new ArgumentOutOfRangeException(nameof(count));
        }

        // ================== PARSERS ==================

        private ushort[] ParseRegistersResponse(byte[] response, int expectedCount)
        {
            try
            {
                if (response.Length < 9)
                    throw new ModbusInvalidResponseException($"Response quá ngắn ({response.Length} bytes), cần ≥9");

                ushort respTransId = (ushort)((response[0] << 8) | response[1]);
                if (respTransId != _messageBuilder.LastTransactionId)
                    throw new ModbusInvalidResponseException(
                        $"Transaction ID mismatch (expected {_messageBuilder.LastTransactionId}, got {respTransId})");

                int byteCount = response[8];
                if (response.Length < 9 + byteCount)
                    throw new ModbusInvalidResponseException($"Response length không khớp ByteCount ({byteCount})");

                ushort[] values = new ushort[expectedCount];
                for (int i = 0; i < expectedCount; i++)
                    values[i] = (ushort)((response[9 + i * 2] << 8) | response[10 + i * 2]);
                return values;
            }
            catch (ModbusInvalidResponseException)
            {
                _adapter.Close();
                throw;
            }
        }

        private bool[] ParseCoilsResponse(byte[] response, int expectedCount)
        {
            try
            {
                if (response.Length < 9)
                    throw new ModbusInvalidResponseException($"Response quá ngắn ({response.Length} bytes), cần ≥9");

                ushort respTransId = (ushort)((response[0] << 8) | response[1]);
                if (respTransId != _messageBuilder.LastTransactionId)
                    throw new ModbusInvalidResponseException(
                        $"Transaction ID mismatch (expected {_messageBuilder.LastTransactionId}, got {respTransId})");

                int byteCount = response[8];
                if (response.Length < 9 + byteCount)
                    throw new ModbusInvalidResponseException($"Response length không khớp ByteCount ({byteCount})");

                bool[] values = new bool[expectedCount];
                for (int i = 0; i < expectedCount; i++)
                    values[i] = ((response[9 + (i / 8)] >> (i % 8)) & 0x01) == 1;
                return values;
            }
            catch (ModbusInvalidResponseException)
            {
                _adapter.Close();
                throw;
            }
        }

        private void ValidateWriteResponse(byte[] response, byte slaveId, byte functionCode)
        {
            try
            {
                if (response.Length < 8)
                    throw new ModbusInvalidResponseException("Write response quá ngắn");

                byte respUnit = response[6];
                byte respFunc = response[7];

                if (respUnit != slaveId)
                    throw new ModbusInvalidResponseException($"Unit ID mismatch (expected {slaveId}, got {respUnit})");

                // PLC exception codes are protocol-valid MBAP frames — do NOT close session (soft).
                if ((respFunc & 0x80) != 0)
                {
                    byte errorCode = response.Length > 8 ? response[8] : (byte)0xFF;
                    throw new ModbusCommunicationException(
                        $"PLC exception (function=0x{functionCode:X2}, error code={errorCode})");
                }

                if (respFunc != functionCode)
                    throw new ModbusInvalidResponseException(
                        $"Unexpected function code (expected 0x{functionCode:X2}, got 0x{respFunc:X2})");
            }
            catch (ModbusInvalidResponseException)
            {
                _adapter.Close();
                throw;
            }
        }

        private static void ValidateAddress(uint address)
        {
            if (address > ushort.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(address), "Address out of range (0–65535)");
        }
    }
}
