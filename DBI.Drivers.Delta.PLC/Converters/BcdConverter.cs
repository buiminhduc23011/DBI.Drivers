using System;

namespace DBI.Drivers.Delta.PLC.Converters
{
    /// <summary>
    /// Converter giữa BCD (Binary Coded Decimal) và int.
    /// Mỗi nibble phải nằm trong [0, 9] — giá trị 0xA–0xF là không hợp lệ BCD.
    /// </summary>
    public static class BcdConverter
    {
        /// <summary>
        /// Chuyển ushort BCD (4 nibbles) sang int.
        /// Ví dụ: 0x1234 → 1234.
        /// </summary>
        public static int ToInt(ushort word)
        {
            ValidateBcd(word);
            int n3 = (word >> 12) & 0xF;
            int n2 = (word >>  8) & 0xF;
            int n1 = (word >>  4) & 0xF;
            int n0 =  word        & 0xF;
            return n3 * 1000 + n2 * 100 + n1 * 10 + n0;
        }

        /// <summary>
        /// Chuyển int (0–9999) sang ushort BCD.
        /// Ví dụ: 1234 → 0x1234.
        /// </summary>
        public static ushort FromInt(int value)
        {
            if (value < 0 || value > 9999)
                throw new ArgumentOutOfRangeException(nameof(value), value,
                    "Giá trị BCD phải nằm trong [0, 9999]");

            int d3 = value / 1000;
            int d2 = (value / 100) % 10;
            int d1 = (value / 10)  % 10;
            int d0 =  value        % 10;
            return (ushort)((d3 << 12) | (d2 << 8) | (d1 << 4) | d0);
        }

        /// <summary>
        /// Kiểm tra mỗi nibble có hợp lệ BCD (0–9) không.
        /// Throw nếu có nibble > 9.
        /// </summary>
        private static void ValidateBcd(ushort word)
        {
            for (int shift = 0; shift <= 12; shift += 4)
            {
                int nibble = (word >> shift) & 0xF;
                if (nibble > 9)
                    throw new ArgumentException(
                        $"Giá trị 0x{word:X4} không phải BCD hợp lệ: nibble tại bit {shift} = {nibble} (phải ≤ 9)");
            }
        }
    }
}
