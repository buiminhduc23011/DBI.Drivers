namespace DBI.Drivers.Omron.Converters;

/// <summary>
/// Converter for 32-bit signed integers (DINT).
/// Combines two 16-bit words into one 32-bit value.
/// Omron stores 32-bit values with the LOW word at the lower address
/// (e.g., D100 = low word, D101 = high word), unlike Modbus.
/// </summary>
public static class DoubleWordConverter
{
    /// <summary>
    /// Combine two words into int32.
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
    /// Omron word order: [low0, high0, low1, high1, ...]
    /// </summary>
    public static int[] ToInt32Array(ushort[] words)
    {
        int[] result = new int[words.Length / 2];
        for (int i = 0; i < result.Length; i++)
            result[i] = ToInt32(words[2 * i + 1], words[2 * i]);
        return result;
    }

    /// <summary>
    /// Convert int32 array to word array in Omron order: [low, high] per value.
    /// </summary>
    public static ushort[] FromInt32Array(int[] values)
    {
        ushort[] result = new ushort[values.Length * 2];
        for (int i = 0; i < values.Length; i++)
        {
            var (high, low) = FromInt32(values[i]);
            result[2 * i] = low;
            result[2 * i + 1] = high;
        }
        return result;
    }

    /// <summary>
    /// Convert FINS byte array directly to int32.
    /// Wire layout: [low_hi, low_lo, high_hi, high_lo] (low word first).
    /// </summary>
    public static int ToInt32FromBytes(byte[] data, int offset = 0)
    {
        return (data[offset + 2] << 24) | (data[offset + 3] << 16) |
               (data[offset] << 8) | data[offset + 1];
    }

    /// <summary>
    /// Convert int32 to FINS byte array (low word first).
    /// </summary>
    public static byte[] ToBytes(int value)
    {
        return new byte[]
        {
            (byte)((value >> 8) & 0xFF),
            (byte)(value & 0xFF),
            (byte)((value >> 24) & 0xFF),
            (byte)((value >> 16) & 0xFF)
        };
    }
}
