using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;

namespace DBI.Drivers.Panasonic;

internal sealed record MewtocolFrame(MewtocolOptions Options, RegisterLocation Point, int Count, ushort[]? Values)
{
    bool Write => Values != null;
    bool Registers => Point.Area is "DT" or "LD";
    string Prefix => (Options.Header == MewtocolHeader.Standard ? "%" : "<") +
        Options.Station.ToString("D2", CultureInfo.InvariantCulture);
    string Code => (Write ? "W" : "R") + (Registers ? "D" : "C");

    static byte Checksum(ReadOnlySpan<byte> text)
    {
        byte check = 0;
        foreach (byte b in text) check ^= b;
        return check;
    }

    public byte[] Encode()
    {
        var text = new StringBuilder(Prefix).Append('#').Append(Code);
        if (Point.Bits)
        {
            text.Append(Count == 1 ? "S" : "P" + Count.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < Count; i++)
            {
                int index = Point.Start + i;
                text.Append(CultureInfo.InvariantCulture, $"{Point.Area}{index / 16:D3}{index % 16:X}");
                if (Values != null) text.Append(Values[i] == 0 ? '0' : '1');
            }
        }
        else
        {
            if (Registers) text.Append(Point.Area[0]);
            else text.Append('C').Append(Point.Area[1]);
            string format = Registers ? "D5" : "D4";
            text.Append(Point.Start.ToString(format, CultureInfo.InvariantCulture));
            text.Append((Point.Start + Count - 1).ToString(format, CultureInfo.InvariantCulture));
            if (Values != null)
                foreach (ushort value in Values)
                    text.Append(BinaryPrimitives.ReverseEndianness(value).ToString("X4", CultureInfo.InvariantCulture));
        }
        byte bcc = Checksum(Encoding.ASCII.GetBytes(text.ToString()));
        return Encoding.ASCII.GetBytes(text.Append($"{bcc:X2}\r").ToString());
    }

    public ushort[] Decode(ReadOnlySpan<byte> line)
    {
        if (line.Length < 8 || !line[..3].SequenceEqual(Encoding.ASCII.GetBytes(Prefix)) ||
            Checksum(line[..^2]) != Hex(line[^2..]))
            throw PlcException.Frame("Invalid MEWTOCOL-COM header, station or checksum.");
        if (line[3] == '!')
        {
            if (line.Length != 8) throw PlcException.Frame("Malformed MEWTOCOL-COM error.");
            throw PlcException.Device(Hex(line[4..6]), "MEWTOCOL-COM command rejected.");
        }
        int width = Point.Bits ? 1 : 4;
        if (line[3] != '$' || !line[4..6].SequenceEqual(Encoding.ASCII.GetBytes(Code)) ||
            line.Length != 8 + (Write ? 0 : Count * width))
            throw PlcException.Frame("Unexpected MEWTOCOL-COM command or response length.");
        if (Write) return [];
        var result = new ushort[Count];
        for (int i = 0; i < Count; i++)
        {
            int offset = 6 + i * width;
            if (Point.Bits)
            {
                if (line[offset] is not (48 or 49)) throw PlcException.Frame("Bad contact value.");
                result[i] = (ushort)(line[offset] - 48);
            }
            else result[i] = BinaryPrimitives.ReverseEndianness(Hex(line.Slice(offset, 4)));
        }
        return result;
    }

    static ushort Hex(ReadOnlySpan<byte> text)
    {
        if (!ushort.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort n) ||
            text.Contains((byte)0)) throw PlcException.Frame("Invalid hexadecimal MEWTOCOL-COM field.");
        return n;
    }
}
