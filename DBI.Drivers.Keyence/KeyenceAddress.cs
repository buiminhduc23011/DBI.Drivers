using System.Globalization;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;

namespace DBI.Drivers.Keyence;

public enum KeyenceModel { Kv3000Le20V, Kv5000BuiltIn, Kv7500BuiltIn, Kv8000BuiltIn }

public static class KeyenceAddress
{
    public static RegisterLocation Parse(KeyenceModel model, PlcTagRequest tag, bool write = false)
    {
        if (!Enum.IsDefined(model)) throw new ArgumentOutOfRangeException(nameof(model));
        int units = RegisterCodec.Units(tag);
        var s = tag.Address.ToUpperInvariant();
        int split = s.StartsWith('R') ? 1 : 2;
        if (s.Length <= split) throw PlcException.Address("Missing KV number.");
        string area = s[..split];
        string number = s[split..];
        bool bit = area is "R" or "MR" or "LR" or "CR";
        int points = PointCount(model, area);
        int offset = bit ? ParseRelay(number) : Decimal(number);
        if (offset + (long)units > points) throw PlcException.Address("Outside KV device allocation.");
        if (bit != (tag.DataType == PlcDataType.Bool))
            throw PlcException.Unsupported("Use Bool for relays and word types for memory.");
        if (write && area is "R" or "CR") throw PlcException.Unsupported("KV input/output and control relays are read-only.");
        if (tag.DataType is PlcDataType.Bytes or PlcDataType.String && tag.ByteOrder == ByteOrder.Device)
            throw PlcException.Conversion("Declare the byte order of the application field.");
        if (tag.DataType is PlcDataType.Int32 or PlcDataType.UInt32 or PlcDataType.Int64 or PlcDataType.UInt64
            or PlcDataType.Float32 or PlcDataType.Float64 && tag.WordOrder == WordOrder.Device)
            throw PlcException.Conversion("Declare the word order of the application field.");
        return new(area, offset, bit);
    }

    internal static int PointCount(KeyenceModel model, string area) => area switch
    {
        "DM" or "EM" => 65535,
        "FM" => 32768,
        "R" => model == KeyenceModel.Kv8000BuiltIn ? 32000 : 16000,
        "MR" => model is KeyenceModel.Kv7500BuiltIn or KeyenceModel.Kv8000BuiltIn ? 64000 : 16000,
        "LR" => 16000,
        "CR" => model is KeyenceModel.Kv7500BuiltIn or KeyenceModel.Kv8000BuiltIn ? 1280 : 640,
        _ => throw PlcException.Address("Unknown KV device.")
    };

    static int Decimal(string text)
    {
        if (text.Length is 0 or > 10 || !text.All(char.IsAsciiDigit) ||
            !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n))
            throw PlcException.Address("Invalid decimal device number.");
        return n;
    }

    static int ParseRelay(string number)
    {
        int dot = number.IndexOf('.');
        int word, bit;
        if (dot >= 0)
        {
            if (number.Length - dot is < 2 or > 3) throw PlcException.Address("Use word.bit with at most two bit digits.");
            word = Decimal(number[..dot]);
            bit = Decimal(number[(dot + 1)..]);
        }
        else
        {
            int combined = Decimal(number);
            word = combined / 100;
            bit = combined % 100;
        }
        if (bit > 15 || word > 3999) throw PlcException.Address("Invalid KV relay word or bit.");
        return word * 16 + bit;
    }

    internal static string HostName(RegisterLocation location)
    {
        int number = location.Bits ? location.Start / 16 * 100 + location.Start % 16 : location.Start;
        return location.Area + number.ToString(CultureInfo.InvariantCulture) + (location.Bits ? "" : ".U");
    }
}
