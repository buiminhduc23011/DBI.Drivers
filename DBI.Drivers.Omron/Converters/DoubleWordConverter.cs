namespace DBI.Drivers.Omron.Converters;

/// <summary>
/// Converter for 32-bit signed integers (DINT).
/// Combines two 16-bit words into one 32-bit value.
/// Handles FINS big-endian byte order.
/// </summary>
public static class DoubleWordConverter
{
    /// <summary>
    /// Combine two words into int32.
    /// Omron uses big-endian: high word first, low word second.
    /// </summary>
    public static int ToInt32(ushort highWord, ushort lowWord)
    {
        return (highWord << 16) | lowWord;
    }

    public static (ushort high, ushort low) FromInt32(int value)
    {
        ushort high = (ushort)((value >> 16) & 0xFFFF);
        ushort low = (ushort)(value & 0xFFFF);
        return (high, low);
    }

    /// <summary>
    /// Convert word array to int32 array.
    /// Words are in big-endian order: [high0, low0, high1, low1, ...]
    /// </summary>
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
            var (high, low) = FromInt32(values[i]);
            result[2 * i] = high;
            result[2 * i + 1] = low;
        }
        return result;
    }

    /// <summary>
    /// Convert FINS big-endian byte array directly to int32.
    /// 4 bytes: [b3, b2, b1, b0] → int32
    /// </summary>
    public static int ToInt32FromBytes(byte[] data, int offset = 0)
    {
        return (data[offset] << 24) | (data[offset + 1] << 16) |
               (data[offset + 2] << 8) | data[offset + 3];
    }

    /// <summary>
    /// Convert int32 to FINS big-endian byte array.
    /// </summary>
    public static byte[] ToBytes(int value)
    {
        return new byte[]
        {
            (byte)((value >> 24) & 0xFF),
            (byte)((value >> 16) & 0xFF),
            (byte)((value >> 8) & 0xFF),
            (byte)(value & 0xFF)
        };
    }
}
