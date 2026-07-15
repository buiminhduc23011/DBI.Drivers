using DBI.Drivers.Modbus.Comm;
using DBI.Drivers.Modbus.Exceptions;
using System;
using System.IO;
using System.Net.Sockets;
// ModbusTCPMessage lives in namespace DBI.Drivers.Modbus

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

        public void Connect()    => _adapter.Connect();
        public void Disconnect() => _adapter.Close();
        public bool IsConnected  => _adapter.IsConnected;
        public void Dispose()    => Disconnect();

        // ================== READ ==================

        public ushort[] ReadHoldingRegisters(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            ValidateAddress(startAddress);
            var frame = _messageBuilder.ReadHoldingRegisters(slaveId, (ushort)startAddress, numberOfPoints);
            return ParseRegistersResponse(Transact(frame), numberOfPoints);
        }

        public ushort[] ReadInputRegisters(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            ValidateAddress(startAddress);
            var frame = _messageBuilder.ReadInputRegisters(slaveId, (ushort)startAddress, numberOfPoints);
            return ParseRegistersResponse(Transact(frame), numberOfPoints);
        }

        public bool[] ReadCoils(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            ValidateAddress(startAddress);
            var frame = _messageBuilder.ReadCoils(slaveId, (ushort)startAddress, numberOfPoints);
            return ParseCoilsResponse(Transact(frame), numberOfPoints);
        }

        public bool[] ReadDiscreteInputs(byte slaveId, uint startAddress, ushort numberOfPoints)
        {
            ValidateAddress(startAddress);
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
            ValidateAddress(startAddress);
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
            ValidateAddress(startAddress);
            var frame = _messageBuilder.WriteMultipleCoils(slaveId, (ushort)startAddress, values);
            ValidateWriteResponse(Transact(frame), slaveId, 0x0F);
        }

        // ================== TRANSPORT ==================

        /// <summary>
        /// Write request then receive one framed MBAP response.
        /// Transport/session failures close the adapter so IsConnected becomes false.
        /// </summary>
        private byte[] Transact(byte[] request)
        {
            try
            {
                _adapter.Write(request, 0, request.Length);
                return _adapter.ReadMbapFrame();
            }
            catch (Exception ex) when (IsSessionError(ex))
            {
                _adapter.Close();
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

                // PLC exception codes are protocol-valid MBAP frames — do NOT close session (soft / ADR-001).
                byte respFunc = response[7];
                if ((respFunc & 0x80) != 0)
                {
                    byte errorCode = response.Length > 8 ? response[8] : (byte)0xFF;
                    throw new ModbusCommunicationException(
                        $"PLC exception (function=0x{respFunc & 0x7F:X2}, error code={errorCode})");
                }

                int byteCount = response[8];
                if (response.Length < 9 + byteCount)
                    throw new ModbusInvalidResponseException($"Response length không khớp ByteCount ({byteCount})");
                if (byteCount < expectedCount * 2)
                    throw new ModbusInvalidResponseException(
                        $"ByteCount {byteCount} too small for {expectedCount} registers");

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

                // PLC exception codes are protocol-valid MBAP frames — do NOT close session (soft / ADR-001).
                byte respFunc = response[7];
                if ((respFunc & 0x80) != 0)
                {
                    byte errorCode = response.Length > 8 ? response[8] : (byte)0xFF;
                    throw new ModbusCommunicationException(
                        $"PLC exception (function=0x{respFunc & 0x7F:X2}, error code={errorCode})");
                }

                int byteCount = response[8];
                if (response.Length < 9 + byteCount)
                    throw new ModbusInvalidResponseException($"Response length không khớp ByteCount ({byteCount})");
                if (byteCount * 8 < expectedCount)
                    throw new ModbusInvalidResponseException(
                        $"ByteCount {byteCount} too small for {expectedCount} coils");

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

                ushort respTransId = (ushort)((response[0] << 8) | response[1]);
                if (respTransId != _messageBuilder.LastTransactionId)
                    throw new ModbusInvalidResponseException(
                        $"Transaction ID mismatch (expected {_messageBuilder.LastTransactionId}, got {respTransId})");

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
