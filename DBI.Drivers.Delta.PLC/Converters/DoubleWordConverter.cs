using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DBI.Drivers.Delta.PLC.Converters
{
    public static class DoubleWordConverter
    {
        public static int ToInt32(ushort lowWord, ushort highWord)
        {
            return (highWord << 16) | lowWord;
        }

        public static (ushort low, ushort high) FromInt32(int value)
        {
            ushort low = (ushort)(value & 0xFFFF);
            ushort high = (ushort)((value >> 16) & 0xFFFF);
            return (low, high);
        }

        public static int[] ToInt32Array(ushort[] words)
        {
            int[] result = new int[words.Length / 2];
            for (int i = 0; i < result.Length; i++)
                result[i] = ToInt32(words[2 * i], words[2 * i + 1]);
            return result;
        }

        public static ushort[] FromInt32Array(int[] values)
        {
            ushort[] result = new ushort[values.Length * 2];
            for (int i = 0; i < values.Length; i++)
            {
                var (low, high) = FromInt32(values[i]);
                result[2 * i] = low;
                result[2 * i + 1] = high;
            }
            return result;
        }
    }
}
