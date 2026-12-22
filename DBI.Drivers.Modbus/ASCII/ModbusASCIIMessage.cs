using System;
using DBI.Drivers.Modbus.Comm;

namespace DBI.Drivers.Modbus.ASCII
{
    /// <summary>
    /// Builder cho Modbus ASCII frames với LRC checksum.
    /// Frame format: :[SlaveAddr][FuncCode][Data][LRC]\r\n
    /// </summary>
    public class ModbusASCIIMessage : BaseMessage
    {
        private const char Header = ':';
        private const string Trailer = "\r";

        // ====== Private helpers ======

        private string BuildReadFrame(byte slaveAddress, uint startAddress, byte functionCode, uint numberOfPoints)
        {
            if (startAddress > ushort.MaxValue || numberOfPoints == 0 || startAddress + numberOfPoints - 1 > ushort.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(startAddress),
                    "Address range must stay within 0-65535.");

            string frame = string.Format("{0:X2}", slaveAddress);
            frame += string.Format("{0:X2}", functionCode);
            frame += string.Format("{0:X4}", startAddress);
            frame += string.Format("{0:X4}", numberOfPoints);
            byte[] bytes = Conversion.HexToBytes(frame);
            return Header + frame + LRC(bytes).ToString("X2") + Trailer;
        }

        public static byte ComputeLrc(ReadOnlySpan<byte> data)
        {
            byte lrc = 0;
            foreach (var b in data)
                lrc += b;

            return (byte)((lrc ^ 0xFF) + 1);
        }

        private static byte LRC(byte[] data)
        {
            if (data == null)
                throw new ArgumentNullException(nameof(data), "Đối số truyền vào là null không hợp lệ");
            byte lrc = 0;
            foreach (byte b in data)
                lrc += b;
            lrc = (byte)((lrc ^ 0xFF) + 1);
            return lrc;
        }

        // ====== Message builders ======

        /// <summary>FC 01 — Read Coil Status</summary>
        public string ReadCoilStatusMessage(byte slaveAddress, uint startAddress, ushort numberOfPoints)
            => BuildReadFrame(slaveAddress, startAddress, FUNCTION_01, numberOfPoints);

        /// <summary>FC 02 — Read Input Status</summary>
        public string ReadInputStatusMessage(byte slaveAddress, uint startAddress, ushort numberOfPoints)
            => BuildReadFrame(slaveAddress, startAddress, FUNCTION_02, numberOfPoints);

        /// <summary>FC 03 — Read Holding Registers</summary>
        public string ReadHoldingRegistersMessage(byte slaveAddress, uint startAddress, ushort numberOfPoints)
            => BuildReadFrame(slaveAddress, startAddress, FUNCTION_03, numberOfPoints);

        /// <summary>FC 04 — Read Input Registers</summary>
        public string ReadInputRegistersMessage(byte slaveAddress, uint startAddress, ushort numberOfPoints)
            => BuildReadFrame(slaveAddress, startAddress, FUNCTION_04, numberOfPoints);

        /// <summary>FC 05 — Write Single Coil</summary>
        public string WriteSingleCoilMessage(byte slaveAddress, uint startAddress, bool value)
        {
            string frame = string.Format("{0:X2}", slaveAddress);
            frame += string.Format("{0:X2}", FUNCTION_05);
            frame += string.Format("{0:X4}", startAddress);
            frame += string.Format("{0:X4}", value ? 0xFF00 : 0x0000);
            byte[] bytes = Conversion.HexToBytes(frame);
            return Header + frame + LRC(bytes).ToString("X2") + Trailer;
        }

        /// <summary>FC 06 — Write Single Register</summary>
        public string WriteSingleRegisterMessage(byte slaveAddress, uint startAddress, byte[] values)
        {
            if (values == null || values.Length < 2)
                throw new ArgumentException("values phải có ít nhất 2 bytes cho FC06", nameof(values));

            string frame = string.Format("{0:X2}", slaveAddress);
            frame += string.Format("{0:X2}", FUNCTION_06);
            frame += string.Format("{0:X4}", startAddress);
            frame += string.Format("{0:X2}", values[0]);
            frame += string.Format("{0:X2}", values[1]);
            byte[] bytes = Conversion.HexToBytes(frame);
            return Header + frame + LRC(bytes).ToString("X2") + Trailer;
        }

        /// <summary>
        /// FC 15 — Write Multiple Coils.
        /// Nhận coilCount tường minh để tránh tính sai số lượng coils.
        /// </summary>
        /// <param name="coilCount">Số lượng coil thực sự cần ghi.</param>
        public string WriteMultipleCoilsMessage(byte slaveAddress, uint startAddress, byte[] values, int coilCount)
        {
            if (values == null || values.Length == 0)
                throw new ArgumentException("values không được rỗng", nameof(values));
            if (coilCount <= 0 || coilCount > values.Length * 8)
                throw new ArgumentOutOfRangeException(nameof(coilCount), $"coilCount ({coilCount}) không hợp lệ");

            string frame = string.Format("{0:X2}", slaveAddress);
            frame += string.Format("{0:X2}", FUNCTION_15);
            frame += string.Format("{0:X4}", startAddress);
            frame += string.Format("{0:X4}", coilCount);
            frame += string.Format("{0:X2}", values.Length);
            foreach (byte item in values)
                frame += string.Format("{0:X2}", item);

            byte[] bytes = Conversion.HexToBytes(frame);
            return Header + frame + LRC(bytes).ToString("X2") + Trailer;
        }

        /// <summary>FC 16 — Write Multiple Registers</summary>
        public string WriteMultipleRegistersMessage(byte slaveAddress, uint startAddress, byte[] values)
        {
            if (values == null || values.Length == 0 || values.Length % 2 != 0)
                throw new ArgumentException("values phải là mảng byte chẵn (2 bytes/register)", nameof(values));

            string frame = string.Format("{0:X2}", slaveAddress);
            frame += string.Format("{0:X2}", FUNCTION_16);
            frame += string.Format("{0:X4}", startAddress);
            frame += string.Format("{0:X4}", values.Length / 2);
            frame += string.Format("{0:X2}", values.Length);
            foreach (byte item in values)
                frame += string.Format("{0:X2}", item);

            byte[] bytes = Conversion.HexToBytes(frame);
            return Header + frame + LRC(bytes).ToString("X2") + Trailer;
        }

        /// <summary>FC 17 — Report Slave ID</summary>
        public string ReportSlaveIDMessage(byte slaveAddress)
        {
            string frame = string.Format("{0:X2}", slaveAddress);
            frame += string.Format("{0:X2}", FUNCTION_17);
            byte[] bytes = Conversion.HexToBytes(frame);
            return Header + frame + LRC(bytes).ToString("X2") + Trailer;
        }
    }
}
