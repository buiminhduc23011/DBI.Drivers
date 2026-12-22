using System.Text;

namespace DBI.Drivers.Siemens;

public static class PlcTypeConverter
{
    public static short ToInt16(byte[] buffer, int offset)
    {
        if (buffer == null) throw new ArgumentNullException(nameof(buffer));
        if (offset < 0 || offset + 2 > buffer.Length) throw new ArgumentOutOfRangeException(nameof(offset));
        return (short)((buffer[offset] << 8) | buffer[offset + 1]);
    }

    public static ushort ToUInt16(byte[] buffer, int offset)
    {
        if (buffer == null) throw new ArgumentNullException(nameof(buffer));
        if (offset < 0 || offset + 2 > buffer.Length) throw new ArgumentOutOfRangeException(nameof(offset));
        return (ushort)((buffer[offset] << 8) | buffer[offset + 1]);
    }

    public static int ToInt32(byte[] buffer, int offset)
    {
        if (buffer == null) throw new ArgumentNullException(nameof(buffer));
        if (offset < 0 || offset + 4 > buffer.Length) throw new ArgumentOutOfRangeException(nameof(offset));
        return (buffer[offset] << 24)
             | (buffer[offset + 1] << 16)
             | (buffer[offset + 2] << 8)
             | buffer[offset + 3];
    }

    public static uint ToUInt32(byte[] buffer, int offset)
    {
        if (buffer == null) throw new ArgumentNullException(nameof(buffer));
        if (offset < 0 || offset + 4 > buffer.Length) throw new ArgumentOutOfRangeException(nameof(offset));
        return (uint)((buffer[offset] << 24)
                    | (buffer[offset + 1] << 16)
                    | (buffer[offset + 2] << 8)
                    | buffer[offset + 3]);
    }

    public static float ToSingle(byte[] buffer, int offset)
    {
        if (buffer == null) throw new ArgumentNullException(nameof(buffer));
        if (offset < 0 || offset + 4 > buffer.Length) throw new ArgumentOutOfRangeException(nameof(offset));
        // S7 uses big-endian, BitConverter uses little-endian on Windows.
        return BitConverter.ToSingle(new[] { buffer[offset + 3], buffer[offset + 2], buffer[offset + 1], buffer[offset] }, 0);
    }

    public static double ToDouble(byte[] buffer, int offset)
    {
        if (buffer == null) throw new ArgumentNullException(nameof(buffer));
        if (offset < 0 || offset + 8 > buffer.Length) throw new ArgumentOutOfRangeException(nameof(offset));
        return BitConverter.ToDouble(new[]
        {
            buffer[offset + 7], buffer[offset + 6], buffer[offset + 5], buffer[offset + 4],
            buffer[offset + 3], buffer[offset + 2], buffer[offset + 1], buffer[offset]
        }, 0);
    }

    public static byte[] Int16ToBytes(short value)
    {
        return new[] { (byte)(value >> 8), (byte)value };
    }

    public static byte[] UInt16ToBytes(ushort value)
    {
        return new[] { (byte)(value >> 8), (byte)value };
    }

    public static byte[] Int32ToBytes(int value)
    {
        return new[]
        {
            (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value
        };
    }

    public static byte[] UInt32ToBytes(uint value)
    {
        return new[]
        {
            (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value
        };
    }

    public static byte[] SingleToBytes(float value)
    {
        var bytes = BitConverter.GetBytes(value);
        // Convert little-endian to big-endian.
        return new[] { bytes[3], bytes[2], bytes[1], bytes[0] };
    }

    public static byte[] DoubleToBytes(double value)
    {
        var bytes = BitConverter.GetBytes(value);
        // Convert little-endian to big-endian.
        return new[]
        {
            bytes[7], bytes[6], bytes[5], bytes[4],
            bytes[3], bytes[2], bytes[1], bytes[0]
        };
    }

    public static byte[] S7StringToByteArray(string text, int maxLength)
    {
        if (maxLength < 0) throw new ArgumentOutOfRangeException(nameof(maxLength));

        var safeText = text ?? string.Empty;
        if (safeText.Length > maxLength)
        {
            safeText = safeText[..maxLength];
        }

        var result = new byte[maxLength + 2];
        result[0] = (byte)maxLength;
        result[1] = (byte)safeText.Length;
        Encoding.ASCII.GetBytes(safeText, 0, safeText.Length, result, 2);
        return result;
    }

    public static string S7StringFromByteArray(byte[] buffer, int offset, int maxLength)
    {
        if (buffer == null) throw new ArgumentNullException(nameof(buffer));
        if (offset < 0 || offset + maxLength + 2 > buffer.Length) throw new ArgumentOutOfRangeException(nameof(offset));

        var actualLength = buffer[offset + 1];
        var safeLength = Math.Min(actualLength, maxLength);
        if (safeLength <= 0) return string.Empty;

        return Encoding.ASCII.GetString(buffer, offset + 2, safeLength);
    }
}
