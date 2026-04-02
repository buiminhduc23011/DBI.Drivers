namespace DBI.Drivers.Omron.Converters;

/// <summary>
/// Converter for 16-bit word values (signed/unsigned).
/// Includes byte-array methods for FINS big-endian data.
/// </summary>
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

    /// <summary>
    /// Convert FINS big-endian byte array to ushort array.
    /// FINS returns data in big-endian: [high byte, low byte] per word.
    /// </summary>
    public static ushort[] FromBigEndianBytes(byte[] data)
    {
        int count = data.Length / 2;
        ushort[] result = new ushort[count];
        for (int i = 0; i < count; i++)
            result[i] = (ushort)((data[i * 2] << 8) | data[i * 2 + 1]);
        return result;
    }

    /// <summary>
    /// Convert ushort array to FINS big-endian byte array.
    /// </summary>
    public static byte[] ToBigEndianBytes(ushort[] words)
    {
        byte[] result = new byte[words.Length * 2];
        for (int i = 0; i < words.Length; i++)
        {
            result[i * 2] = (byte)((words[i] >> 8) & 0xFF);
            result[i * 2 + 1] = (byte)(words[i] & 0xFF);
        }
        return result;
    }

    /// <summary>
    /// Convert FINS big-endian byte array directly to short array.
    /// </summary>
    public static short[] ToInt16ArrayFromBytes(byte[] data)
    {
        ushort[] words = FromBigEndianBytes(data);
        return ToInt16Array(words);
    }
}
