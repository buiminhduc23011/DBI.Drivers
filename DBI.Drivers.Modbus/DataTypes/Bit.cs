using System;
using System.Collections.Generic;
using System.Text;
using System.Collections;

namespace DBI.Drivers.Modbus.DataTypes
{
    public class Bit 
    {

        /// <summary>
        /// Phương thức chuyển đổi mảng dữ liệu kiểu byte thành mảng dữ liệu kiểu bool.
        /// </summary>
        /// <param name="value">Mảng giá trị kiểu byte</param>
        /// <returns>Mảng giá trị kiểu bool, bit thấp nhất của byte đầu tiên đứng trước (Modbus LSB-first)</returns>
        public static bool[] ToArray(byte[] value)
        {
            List<bool> result = new List<bool>();
            BitArray bits = new BitArray(value);           
            for (int i = 0; i < bits.Count; i++)
            {
                result.Add(bits[i]);
            }
            return result.ToArray();
        }

        /// <summary>
        /// Như <see cref="ToArray(byte[])"/> nhưng chỉ trả về <paramref name="count"/> bit đầu tiên.
        /// Modbus cho phép byte cuối chứa các bit đệm, nên caller phải cắt theo số điểm đã yêu cầu.
        /// </summary>
        public static bool[] ToArray(byte[] value, int count)
        {
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            var all = ToArray(value);
            if (count >= all.Length) return all;

            var trimmed = new bool[count];
            Array.Copy(all, trimmed, count);
            return trimmed;
        }

        /// <summary>
        /// Phương thức chuyển đổi mảng dữ liệu kiểu bool thành mảng dữ liệu kiểu byte.
        /// Modbus đóng gói coil đầu tiên vào bit thấp nhất (LSB) của byte đầu tiên.
        /// </summary>
        /// <param name="bits">Mảng giá trị kiểu bool (không bị thay đổi)</param>
        /// <returns>Trả về mảng giá trị kiểu byte</returns>
        public static byte[] ToByteArray(bool[] bits)
        {
            if (bits is null) throw new ArgumentNullException(nameof(bits));

            var bytes = new byte[(bits.Length + 7) / 8];
            for (int i = 0; i < bits.Length; i++)
            {
                if (bits[i])
                    bytes[i / 8] |= (byte)(1 << (i % 8));
            }

            return bytes;
        }

        public static bool GetValue(byte value, int bit)
        {
            if ((value & (int)Math.Pow(2, bit)) != 0)
                return true;
            else
                return false;
        }

        public static byte SetBit(byte value, int bit)
        {
            return (byte)(value | (byte)Math.Pow(2, bit));
        }

        public static byte ClearBit(byte value, int bit)
        {
            return (byte)(value & (byte)(~(byte)Math.Pow(2, bit)));
        }
    }
}
