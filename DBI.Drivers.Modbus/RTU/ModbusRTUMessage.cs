using System;

namespace DBI.Drivers.Modbus.RTU
{
    /// <summary>
    /// Builder cho Modbus RTU frames.
    /// RTU Frame structure:
    ///   Request:  [Addr:1][Func:1][StartAddr:2][Quantity:2][CRC:2]
    ///   Response: [Addr:1][Func:1][ByteCount:1][Data:N][CRC:2]
    ///
    /// CRC-16/MODBUS: polynomial 0xA001, initial 0xFFFF, low byte first.
    /// </summary>
    public class ModbusRTUMessage
    {
        // ====== Public API ======

        /// <summary>FC 01 — Read Coils</summary>
        public byte[] ReadCoils(byte slaveId, ushort startAddress, ushort quantity)
            => BuildReadRequest(slaveId, 0x01, startAddress, quantity);

        /// <summary>FC 02 — Read Discrete Inputs</summary>
        public byte[] ReadDiscreteInputs(byte slaveId, ushort startAddress, ushort quantity)
            => BuildReadRequest(slaveId, 0x02, startAddress, quantity);

        /// <summary>FC 03 — Read Holding Registers</summary>
        public byte[] ReadHoldingRegisters(byte slaveId, ushort startAddress, ushort quantity)
            => BuildReadRequest(slaveId, 0x03, startAddress, quantity);

        /// <summary>FC 04 — Read Input Registers</summary>
        public byte[] ReadInputRegisters(byte slaveId, ushort startAddress, ushort quantity)
            => BuildReadRequest(slaveId, 0x04, startAddress, quantity);

        /// <summary>FC 05 — Write Single Coil</summary>
        public byte[] WriteSingleCoil(byte slaveId, ushort address, bool value)
        {
            ushort coilValue = value ? (ushort)0xFF00 : (ushort)0x0000;
            return BuildWriteSingleRequest(slaveId, 0x05, address, coilValue);
        }

        /// <summary>FC 06 — Write Single Register</summary>
        public byte[] WriteSingleRegister(byte slaveId, ushort address, ushort value)
            => BuildWriteSingleRequest(slaveId, 0x06, address, value);

        /// <summary>FC 0F (15) — Write Multiple Coils</summary>
        public byte[] WriteMultipleCoils(byte slaveId, ushort startAddress, bool[] values)
        {
            if (values == null || values.Length == 0)
                throw new ArgumentException("values không được rỗng", nameof(values));
            if (values.Length > 1968)
                throw new ArgumentOutOfRangeException(nameof(values), values.Length,
                    "FC15 supports at most 1968 coils per request.");

            int byteCount = (values.Length + 7) / 8;
            byte[] coilBytes = new byte[byteCount];
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i])
                    coilBytes[i / 8] |= (byte)(1 << (i % 8));
            }

            // PDU: [Addr][Func][StartHi][StartLo][QuantHi][QuantLo][ByteCount][Data...][CRC_Lo][CRC_Hi]
            int frameLen = 7 + byteCount + 2;
            byte[] frame = new byte[frameLen];
            frame[0] = slaveId;
            frame[1] = 0x0F;
            frame[2] = (byte)(startAddress >> 8);
            frame[3] = (byte)(startAddress & 0xFF);
            frame[4] = (byte)(values.Length >> 8);
            frame[5] = (byte)(values.Length & 0xFF);
            frame[6] = (byte)byteCount;
            Array.Copy(coilBytes, 0, frame, 7, byteCount);
            AppendCrc(frame);
            return frame;
        }

        /// <summary>FC 10 (16) — Write Multiple Registers</summary>
        public byte[] WriteMultipleRegisters(byte slaveId, ushort startAddress, ushort[] values)
        {
            if (values == null || values.Length == 0)
                throw new ArgumentException("values không được rỗng", nameof(values));
            if (values.Length > 123)
                throw new ArgumentOutOfRangeException(nameof(values), values.Length,
                    "FC16 supports at most 123 registers per request.");

            int byteCount = values.Length * 2;
            // PDU: [Addr][Func][StartHi][StartLo][QuantHi][QuantLo][ByteCount][Data...][CRC_Lo][CRC_Hi]
            int frameLen = 7 + byteCount + 2;
            byte[] frame = new byte[frameLen];
            frame[0] = slaveId;
            frame[1] = 0x10;
            frame[2] = (byte)(startAddress >> 8);
            frame[3] = (byte)(startAddress & 0xFF);
            frame[4] = (byte)(values.Length >> 8);
            frame[5] = (byte)(values.Length & 0xFF);
            frame[6] = (byte)byteCount;
            for (int i = 0; i < values.Length; i++)
            {
                frame[7 + i * 2] = (byte)(values[i] >> 8);
                frame[8 + i * 2] = (byte)(values[i] & 0xFF);
            }
            AppendCrc(frame);
            return frame;
        }

        // ====== CRC verification ======

        /// <summary>
        /// Verify CRC của response frame.
        /// CRC nằm ở 2 byte cuối (lo byte trước, hi byte sau).
        /// </summary>
        public static bool VerifyCrc(byte[] frame)
        {
            if (frame == null || frame.Length < 4) return false;
            ushort computed = ComputeCrc(frame, frame.Length - 2);
            byte lo = (byte)(computed & 0xFF);
            byte hi = (byte)(computed >> 8);
            return frame[frame.Length - 2] == lo && frame[frame.Length - 1] == hi;
        }

        // ====== Private helpers ======

        private static byte[] BuildReadRequest(byte slaveId, byte functionCode, ushort startAddress, ushort quantity)
        {
            // [Addr:1][Func:1][StartHi:1][StartLo:1][QuantHi:1][QuantLo:1][CRC_Lo:1][CRC_Hi:1] = 8 bytes
            byte[] frame = new byte[8];
            frame[0] = slaveId;
            frame[1] = functionCode;
            frame[2] = (byte)(startAddress >> 8);
            frame[3] = (byte)(startAddress & 0xFF);
            frame[4] = (byte)(quantity >> 8);
            frame[5] = (byte)(quantity & 0xFF);
            AppendCrc(frame);
            return frame;
        }

        private static byte[] BuildWriteSingleRequest(byte slaveId, byte functionCode, ushort address, ushort value)
        {
            // [Addr:1][Func:1][AddrHi:1][AddrLo:1][ValueHi:1][ValueLo:1][CRC_Lo:1][CRC_Hi:1] = 8 bytes
            byte[] frame = new byte[8];
            frame[0] = slaveId;
            frame[1] = functionCode;
            frame[2] = (byte)(address >> 8);
            frame[3] = (byte)(address & 0xFF);
            frame[4] = (byte)(value >> 8);
            frame[5] = (byte)(value & 0xFF);
            AppendCrc(frame);
            return frame;
        }

        /// <summary>
        /// Tính CRC và ghi vào 2 byte cuối của frame (low byte trước, high byte sau).
        /// </summary>
        private static void AppendCrc(byte[] frame)
        {
            ushort crc = ComputeCrc(frame, frame.Length - 2);
            frame[frame.Length - 2] = (byte)(crc & 0xFF);  // CRC Low
            frame[frame.Length - 1] = (byte)(crc >> 8);    // CRC High
        }

        /// <summary>
        /// CRC-16/MODBUS: polynomial 0xA001, initial value 0xFFFF.
        /// Tính trên length bytes đầu của frame.
        /// </summary>
        public static ushort ComputeCrc(byte[] data, int length)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (length > data.Length) throw new ArgumentOutOfRangeException(nameof(length));

            ushort crc = 0xFFFF;
            for (int i = 0; i < length; i++)
            {
                crc ^= data[i];
                for (int j = 0; j < 8; j++)
                {
                    if ((crc & 0x0001) != 0)
                        crc = (ushort)((crc >> 1) ^ 0xA001);
                    else
                        crc >>= 1;
                }
            }
            return crc;
        }
    }
}
