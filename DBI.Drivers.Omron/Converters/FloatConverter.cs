namespace DBI.Drivers.Omron.Converters;

/// <summary>
/// Converter for 32-bit IEEE 754 floating-point values (REAL).
/// Combines two 16-bit words into one float.
/// Handles FINS big-endian byte order.
/// </summary>
public static class FloatConverter
{
    /// <summary>
    /// Combine two words (big-endian order) into float.
    /// Omron: high word first, low word second.
    /// </summary>
    public static float ToFloat(ushort highWord, ushort lowWord)
    {
        byte[] bytes = new byte[4];
        // Big-endian to little-endian for BitConverter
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
            var (high, low) = FromFloat(values[i]);
            result[2 * i] = high;
            result[2 * i + 1] = low;
        }
        return result;
    }

    /// <summary>
    /// Convert FINS big-endian 4 bytes directly to float.
    /// </summary>
    public static float ToFloatFromBytes(byte[] data, int offset = 0)
    {
        // FINS big-endian: [b3, b2, b1, b0]
        // BitConverter needs little-endian: [b0, b1, b2, b3]
        byte[] le = new byte[4];
        le[0] = data[offset + 3];
        le[1] = data[offset + 2];
        le[2] = data[offset + 1];
        le[3] = data[offset];
        return BitConverter.ToSingle(le, 0);
    }

    /// <summary>
    /// Convert float to FINS big-endian 4 bytes.
    /// </summary>
    public static byte[] ToBytes(float value)
    {
        byte[] le = BitConverter.GetBytes(value);
        // Little-endian to big-endian
        return new byte[] { le[3], le[2], le[1], le[0] };
    }
}
