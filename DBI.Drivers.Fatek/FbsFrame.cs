using System.Globalization;
using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;

namespace DBI.Drivers.Fatek;

internal sealed class FbsFrame(byte station, RegisterLocation location, int count, ushort[]? values)
{
    readonly string _header = "\u0002" + station.ToString("X2", CultureInfo.InvariantCulture) +
        ((location.Bits, values != null) switch
        {
            (true, false) => "44",
            (true, true) => "45",
            (false, false) => "46",
            (false, true) => "47"
        });

    public byte[] Encode()
    {
        var text = new StringBuilder(_header);
        text.Append((count & 255).ToString("X2", CultureInfo.InvariantCulture));
        text.Append(location.Area);
        text.Append(location.Start.ToString(location.Area is "R" or "D" ? "D5" : "D4", CultureInfo.InvariantCulture));
        if (values != null)
            foreach (ushort value in values)
                text.Append(value.ToString(location.Bits ? "X1" : "X4", CultureInfo.InvariantCulture));
        string body = text.ToString();
        return Encoding.ASCII.GetBytes(body + Checksum(body).ToString("X2", CultureInfo.InvariantCulture) + '\u0003');
    }

    static int Checksum(ReadOnlySpan<char> body)
    {
        int sum = 0;
        foreach (char c in body) sum += c;
        return sum & 255;
    }

    static ushort Hex(ReadOnlySpan<char> field)
    {
        int result = 0;
        foreach (char c in field)
        {
            int digit = c switch
            {
                >= '0' and <= '9' => c - '0',
                >= 'A' and <= 'F' => c - 'A' + 10,
                _ => throw PlcException.Frame("Non-hexadecimal FBs field.")
            };
            result = (result << 4) | digit;
        }
        return (ushort)result;
    }

    // ETX has already been consumed by the bounded line reader.
    public ushort[] Decode(byte[] reply)
    {
        var text = Encoding.ASCII.GetString(reply).AsSpan();
        if (text.Length < 8 || !text.StartsWith(_header, StringComparison.Ordinal) ||
            Hex(text[^2..]) != Checksum(text[..^2]))
            throw PlcException.Frame("Invalid FBs start, station, command or checksum.");
        ushort status = Hex(text.Slice(5, 1));
        var data = text[6..^2];
        if (status != 0)
        {
            if (!data.IsEmpty || status is not (2 or 4 or 5 or 6 or 7 or 9 or 10))
                throw PlcException.Frame("Invalid FBs error reply.");
            throw PlcException.Device(status, $"FBs command rejected ({status:X}).");
        }
        int width = location.Bits ? 1 : 4;
        if (data.Length != (values == null ? count * width : 0))
            throw PlcException.Frame("FBs payload size does not match command.");
        if (values != null) return [];
        var result = new ushort[count];
        for (int i = 0; i < count; i++)
        {
            result[i] = Hex(data.Slice(i * width, width));
            if (location.Bits && result[i] > 1) throw PlcException.Frame("Invalid FBs contact state.");
        }
        return result;
    }
}
