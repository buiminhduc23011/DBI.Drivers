using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DBI.Drivers.Delta.PLC.Converters
{
    public static class FloatConverter
    {
        public static float ToFloat(ushort lowWord, ushort highWord)
        {
            byte[] bytes = new byte[4];
            bytes[0] = (byte)(lowWord & 0xFF);
            bytes[1] = (byte)(lowWord >> 8);
            bytes[2] = (byte)(highWord & 0xFF);
            bytes[3] = (byte)(highWord >> 8);
            return BitConverter.ToSingle(bytes, 0);
        }

        public static (ushort low, ushort high) FromFloat(float value)
        {
            byte[] bytes = BitConverter.GetBytes(value);
            ushort low = (ushort)(bytes[0] | (bytes[1] << 8));
            ushort high = (ushort)(bytes[2] | (bytes[3] << 8));
            return (low, high);
        }

        public static float[] ToFloatArray(ushort[] words)
        {
            float[] result = new float[words.Length / 2];
            for (int i = 0; i < result.Length; i++)
                result[i] = ToFloat(words[2 * i], words[2 * i + 1]);
            return result;
        }

        public static ushort[] FromFloatArray(float[] values)
        {
            ushort[] result = new ushort[values.Length * 2];
            for (int i = 0; i < values.Length; i++)
            {
                var (low, high) = FromFloat(values[i]);
                result[2 * i] = low;
                result[2 * i + 1] = high;
            }
            return result;
        }
    }
}
