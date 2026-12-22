using System;
using System.Collections.Generic;

namespace DBI.Drivers.Modbus
{
    public class ModbusTCPMessage
    {
        private ushort transactionId = 0;   // tăng dần mỗi request
        private const ushort protocolId = 0; // luôn = 0 trong Modbus TCP

        /// <summary>
        /// Transaction ID của request gần nhất — dùng để verify response (BUG-12).
        /// </summary>
        public ushort LastTransactionId => transactionId;

        public byte[] BuildRaw(byte unitId, byte[] pdu)
        {
            ArgumentNullException.ThrowIfNull(pdu);
            if (pdu.Length < 1 || pdu.Length > 253) throw new ArgumentOutOfRangeException(nameof(pdu));
            return BuildRequest(unitId, pdu[0], pdu[1..]);
        }

        // ========== Hàm tiện ích ==========
        private byte[] BuildRequest(ushort unitId, byte functionCode, byte[] pduData)
        {
            transactionId++;
            ushort length = (ushort)(pduData.Length + 2); // UnitId + FunctionCode + Data

            List<byte> frame = new List<byte>();

            // MBAP Header
            frame.AddRange(BitConverter.GetBytes((ushort)System.Net.IPAddress.HostToNetworkOrder((short)transactionId))); // Transaction ID
            frame.AddRange(BitConverter.GetBytes((ushort)System.Net.IPAddress.HostToNetworkOrder((short)protocolId)));   // Protocol ID
            frame.AddRange(BitConverter.GetBytes((ushort)System.Net.IPAddress.HostToNetworkOrder((short)length)));       // Length
            frame.Add((byte)unitId);                                                                                     // Unit ID

            // PDU
            frame.Add(functionCode);
            frame.AddRange(pduData);

            return frame.ToArray();
        }

        // ========== Các hàm tạo message ==========

        /// <summary>
        /// Read Holding Registers (Function 03)
        /// </summary>
        public byte[] ReadHoldingRegisters(ushort unitId, ushort startAddress, ushort numberOfPoints)
        {
            byte[] pdu = new byte[4];
            pdu[0] = (byte)(startAddress >> 8);
            pdu[1] = (byte)(startAddress & 0xFF);
            pdu[2] = (byte)(numberOfPoints >> 8);
            pdu[3] = (byte)(numberOfPoints & 0xFF);

            return BuildRequest(unitId, 0x03, pdu);
        }

        /// <summary>
        /// Read Input Registers (Function 04)
        /// </summary>
        public byte[] ReadInputRegisters(ushort unitId, ushort startAddress, ushort numberOfPoints)
        {
            byte[] pdu = new byte[4];
            pdu[0] = (byte)(startAddress >> 8);
            pdu[1] = (byte)(startAddress & 0xFF);
            pdu[2] = (byte)(numberOfPoints >> 8);
            pdu[3] = (byte)(numberOfPoints & 0xFF);

            return BuildRequest(unitId, 0x04, pdu);
        }

        /// <summary>
        /// Write Single Register (Function 06)
        /// </summary>
        public byte[] WriteSingleRegister(ushort unitId, ushort address, ushort value)
        {
            byte[] pdu = new byte[4];
            pdu[0] = (byte)(address >> 8);
            pdu[1] = (byte)(address & 0xFF);
            pdu[2] = (byte)(value >> 8);
            pdu[3] = (byte)(value & 0xFF);

            return BuildRequest(unitId, 0x06, pdu);
        }

        /// <summary>
        /// Write Multiple Registers (Function 16)
        /// </summary>
        public byte[] WriteMultipleRegisters(ushort unitId, ushort startAddress, ushort[] values)
        {
            if (values == null || values.Length == 0)
                throw new ArgumentException("values must not be empty", nameof(values));
            if (values.Length > 123)
                throw new ArgumentOutOfRangeException(nameof(values), values.Length,
                    "FC16 supports at most 123 registers per request.");

            int byteCount = values.Length * 2;
            byte[] pdu = new byte[5 + byteCount];

            // Starting Address
            pdu[0] = (byte)(startAddress >> 8);
            pdu[1] = (byte)(startAddress & 0xFF);

            // Quantity
            pdu[2] = (byte)(values.Length >> 8);
            pdu[3] = (byte)(values.Length & 0xFF);

            // Byte count
            pdu[4] = (byte)byteCount;

            // Values
            for (int i = 0; i < values.Length; i++)
            {
                pdu[5 + i * 2] = (byte)(values[i] >> 8);
                pdu[6 + i * 2] = (byte)(values[i] & 0xFF);
            }

            return BuildRequest(unitId, 0x10, pdu);
        }

        /// <summary>
        /// Write Single Coil (Function 05)
        /// </summary>
        public byte[] WriteSingleCoil(ushort unitId, ushort address, bool value)
        {
            byte[] pdu = new byte[4];
            pdu[0] = (byte)(address >> 8);
            pdu[1] = (byte)(address & 0xFF);
            pdu[2] = value ? (byte)0xFF : (byte)0x00;
            pdu[3] = 0x00;

            return BuildRequest(unitId, 0x05, pdu);
        }
        /// <summary>
        /// Write Multiple Coils (Function 15 / 0x0F)
        /// </summary>
        public byte[] WriteMultipleCoils(ushort unitId, ushort startAddress, bool[] values)
        {
            if (values == null || values.Length == 0)
                throw new ArgumentException("Values cannot be null or empty", nameof(values));

            ushort quantityOfOutputs = (ushort)values.Length;

            // convert bool[] -> byte[] (bit packed)
            int byteCount = (quantityOfOutputs + 7) / 8;
            byte[] coilBytes = new byte[byteCount];
            for (int i = 0; i < quantityOfOutputs; i++)
            {
                if (values[i])
                    coilBytes[i / 8] |= (byte)(1 << (i % 8));
            }

            // PDU = start addr (2) + quantity (2) + byte count (1) + values (N)
            byte[] pdu = new byte[5 + coilBytes.Length];
            pdu[0] = (byte)(startAddress >> 8);
            pdu[1] = (byte)(startAddress & 0xFF);
            pdu[2] = (byte)(quantityOfOutputs >> 8);
            pdu[3] = (byte)(quantityOfOutputs & 0xFF);
            pdu[4] = (byte)coilBytes.Length;
            Array.Copy(coilBytes, 0, pdu, 5, coilBytes.Length);

            return BuildRequest(unitId, 0x0F, pdu);
        }

        /// <summary>
        /// Read Coils (Function 01)
        /// </summary>
        public byte[] ReadCoils(ushort unitId, ushort startAddress, ushort numberOfPoints)
        {
            byte[] pdu = new byte[4];
            pdu[0] = (byte)(startAddress >> 8);
            pdu[1] = (byte)(startAddress & 0xFF);
            pdu[2] = (byte)(numberOfPoints >> 8);
            pdu[3] = (byte)(numberOfPoints & 0xFF);

            return BuildRequest(unitId, 0x01, pdu);
        }

        /// <summary>
        /// Read Discrete Inputs (Function 02)
        /// </summary>
        public byte[] ReadDiscreteInputs(ushort unitId, ushort startAddress, ushort numberOfPoints)
        {
            byte[] pdu = new byte[4];
            pdu[0] = (byte)(startAddress >> 8);
            pdu[1] = (byte)(startAddress & 0xFF);
            pdu[2] = (byte)(numberOfPoints >> 8);
            pdu[3] = (byte)(numberOfPoints & 0xFF);

            return BuildRequest(unitId, 0x02, pdu);
        }
    }
}
