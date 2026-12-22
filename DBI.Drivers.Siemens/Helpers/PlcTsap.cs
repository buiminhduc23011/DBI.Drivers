using System.Globalization;

namespace DBI.Drivers.Siemens;

public static class PlcTsap
{
    public static bool TryParse(string? value, out ushort tsap)
    {
        tsap = 0;

        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        string normalized = NormalizeCore(value);
        return normalized.Length is > 0 and <= 4
            && ushort.TryParse(normalized, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out tsap);
    }

    public static ushort Parse(string? value, string fieldName)
    {
        if (TryParse(value, out ushort tsap))
        {
            return tsap;
        }

        throw new FormatException($"{fieldName} khong hop le. Hay nhap theo dang hex nhu 1000, 0200 hoac 10.00.");
    }

    public static string Normalize(string? value)
    {
        return Format(Parse(value, "TSAP"));
    }

    public static string Format(ushort tsap)
    {
        return tsap.ToString("X4", CultureInfo.InvariantCulture);
    }

    private static string NormalizeCore(string value)
    {
        string normalized = value.Trim().ToUpperInvariant();
        if (normalized.StartsWith("0X", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        normalized = normalized.Replace(".", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal);

        return normalized;
    }
}
