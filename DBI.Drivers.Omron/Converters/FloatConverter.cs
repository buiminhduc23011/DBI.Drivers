namespace DBI.Drivers.Omron.Converters;

/// <summary>
/// Converter for 32-bit IEEE 754 floating-point values (REAL).
/// Combines two 16-bit words into one float.
/// Omron stores 32-bit values with the LOW word at the lower address
/// (e.g., D100 = low word, D101 = high word).
/// </summary>
public static class FloatConverter
{
    /// <summary>
    /// Combine two words into float.
    /// </summary>
    public static float ToFloat(ushort highWord, ushort lowWord)
    {
        byte[] bytes = new byte[4];
        // Big-endian words to little-endian bytes for BitConverter
        bytes[0] = (byte)(lowWord & 0xFF);
        bytes[1] = (byte)(lowWord >> 8);
        bytes[2] = (byte)(highWord & 0xFF);
        bytes[3] = (byte)(highWord >> 8);
        return BitConverter.ToSingle(bytes, 0);
    }

    public static (ushort high, ushort low) FromFloat(float value)
    {
        byte[] bytes = BitConverter.GetBytes(value);
        ushort low = (ushort)(bytes[0] | (bytes[1] << 8));
        ushort high = (ushort)(bytes[2] | (bytes[3] << 8));
        return (high, low);
    }

    /// <summary>
    /// Convert word array to float array.
    /// Omron word order: [low0, high0, low1, high1, ...]
    /// </summary>
    public static float[] ToFloatArray(ushort[] words)
    {
        float[] result = new float[words.Length / 2];
        for (int i = 0; i < result.Length; i++)
            result[i] = ToFloat(words[2 * i + 1], words[2 * i]);
        return result;
    }

    /// <summary>
    /// Convert float array to word array in Omron order: [low, high] per value.
    /// </summary>
    public static ushort[] FromFloatArray(float[] values)
    {
        ushort[] result = new ushort[values.Length * 2];
        for (int i = 0; i < values.Length; i++)
        {
            var (high, low) = FromFloat(values[i]);
            result[2 * i] = low;
            result[2 * i + 1] = high;
        }
        return result;
    }

    /// <summary>
    /// Convert FINS 4 bytes directly to float.
    /// Wire layout: [low_hi, low_lo, high_hi, high_lo] (low word first).
    /// </summary>
    public static float ToFloatFromBytes(byte[] data, int offset = 0)
    {
        byte[] le = new byte[4];
        le[0] = data[offset + 1]; // low word, low byte
        le[1] = data[offset];     // low word, high byte
        le[2] = data[offset + 3]; // high word, low byte
        le[3] = data[offset + 2]; // high word, high byte
        return BitConverter.ToSingle(le, 0);
    }

    /// <summary>
    /// Convert float to FINS 4 bytes (low word first).
    /// </summary>
    public static byte[] ToBytes(float value)
    {
        byte[] le = BitConverter.GetBytes(value);
        // little-endian [b0,b1,b2,b3] → wire [low_hi, low_lo, high_hi, high_lo]
        return new byte[] { le[1], le[0], le[3], le[2] };
    }
}
