using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DBI.Drivers.Delta.PLC.Converters
{
    public static class WordConverter
    {
        public static short ToInt16(ushort word) => unchecked((short)word);
        public static ushort FromInt16(short value) => unchecked((ushort)value);

        public static ushort ToUInt16(ushort word) => word;

        public static short[] ToInt16Array(ushort[] words)
        {
            short[] result = new short[words.Length];
            for (int i = 0; i < words.Length; i++)
                result[i] = unchecked((short)words[i]);
            return result;
        }

        public static ushort[] FromInt16Array(short[] values)
        {
            ushort[] result = new ushort[values.Length];
            for (int i = 0; i < values.Length; i++)
                result[i] = unchecked((ushort)values[i]);
            return result;
        }
    }
}
