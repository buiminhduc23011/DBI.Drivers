using System.Text;

namespace DBI.Drivers.Omron.Converters;

/// <summary>
/// Converter for ASCII strings stored in PLC word registers.
/// Each word holds 2 ASCII characters (big-endian: high byte = first char).
/// Example: DM100 = "He", DM101 = "ll", DM102 = "o\0" → "Hello"
/// </summary>
public static class StringConverter
{
    /// <summary>
    /// Convert word array to ASCII string.
    /// Each word stores 2 characters (high byte first, low byte second).
    /// Stops at null terminator or end of array.
    /// </summary>
    public static string ToString(ushort[] words)
    {
        var sb = new StringBuilder(words.Length * 2);
        foreach (var word in words)
        {
            char highChar = (char)((word >> 8) & 0xFF);
            char lowChar = (char)(word & 0xFF);

            if (highChar == '\0') break;
            sb.Append(highChar);

            if (lowChar == '\0') break;
            sb.Append(lowChar);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Convert ASCII string to word array.
    /// Pads with null bytes if string length is less than maxWords * 2.
    /// </summary>
    /// <param name="value">ASCII string to convert.</param>
    /// <param name="maxWords">Maximum number of words (each holds 2 chars).</param>
    public static ushort[] FromString(string value, int maxWords)
    {
        if (maxWords <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxWords), "Max words must be positive.");

        ushort[] result = new ushort[maxWords];
        int charIndex = 0;

        for (int i = 0; i < maxWords; i++)
        {
            byte highByte = charIndex < value.Length ? (byte)value[charIndex++] : (byte)0;
            byte lowByte = charIndex < value.Length ? (byte)value[charIndex++] : (byte)0;
            result[i] = (ushort)((highByte << 8) | lowByte);
        }

        return result;
    }

    /// <summary>
    /// Convert FINS big-endian byte array directly to string.
    /// </summary>
    public static string ToStringFromBytes(byte[] data)
    {
        var sb = new StringBuilder(data.Length);
        foreach (byte b in data)
        {
            if (b == 0) break;
            sb.Append((char)b);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Convert string to FINS big-endian byte array.
    /// </summary>
    public static byte[] ToBytes(string value, int byteLength)
    {
        byte[] result = new byte[byteLength];
        byte[] strBytes = Encoding.ASCII.GetBytes(value);
        int copyLen = Math.Min(strBytes.Length, byteLength);
        Array.Copy(strBytes, result, copyLen);
        return result;
    }
}
