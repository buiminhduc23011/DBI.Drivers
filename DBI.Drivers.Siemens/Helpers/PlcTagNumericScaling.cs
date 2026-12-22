using System.Globalization;
using System.Text.RegularExpressions;

namespace DBI.Drivers.Siemens;

public static class PlcTagNumericScaling
{
    public static bool UsesScaledIntegerDisplay(PlcTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        return tag.DecimalPlaces > 0 && IsIntegerType(tag.DataType);
    }

    public static bool UsesFixedDecimalDisplay(PlcTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        return tag.DecimalPlaces > 0 && IsFloatingPointType(tag.DataType);
    }

    public static bool AllowsFractionalInput(PlcTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        return UsesScaledIntegerDisplay(tag) || IsFloatingPointType(tag.DataType);
    }

    public static bool IsSignedNumericType(PlcTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);

        return NormalizeType(tag.DataType) switch
        {
            "int" or "int16" or "dint" or "int32" or "real" or "float" or "double" or "lreal" => true,
            _ => false
        };
    }

    public static bool IsValidPartialInput(PlcTag tag, string text)
    {
        ArgumentNullException.ThrowIfNull(tag);
        text ??= string.Empty;

        if (!IsSupportedNumericType(tag.DataType))
        {
            return false;
        }

        string signPattern = IsSignedNumericType(tag) ? "-?" : string.Empty;
        string pattern;

        if (UsesScaledIntegerDisplay(tag) || UsesFixedDecimalDisplay(tag))
        {
            pattern = $"^{signPattern}\\d*(?:[\\.,]\\d{{0,{tag.DecimalPlaces}}})?$";
        }
        else if (IsFloatingPointType(tag.DataType))
        {
            pattern = $"^{signPattern}\\d*(?:[\\.,]\\d*)?$";
        }
        else
        {
            pattern = $"^{signPattern}\\d*$";
        }

        if (!Regex.IsMatch(text, pattern))
        {
            return false;
        }

        return FitsInputLength(tag, text);
    }

    public static string FormatDisplayValue(PlcTag tag, object value, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(tag);

        if (value == null)
        {
            return string.Empty;
        }

        culture ??= CultureInfo.CurrentCulture;

        if (UsesScaledIntegerDisplay(tag) && TryConvertToDecimal(value, out var rawValue))
        {
            decimal scaledValue = rawValue / GetScaleFactor(tag.DecimalPlaces);
            return scaledValue.ToString($"F{tag.DecimalPlaces}", culture);
        }

        if (UsesFixedDecimalDisplay(tag) && TryConvertToDecimal(value, out var fixedValue))
        {
            return fixedValue.ToString($"F{tag.DecimalPlaces}", culture);
        }

        return value switch
        {
            float f => f.ToString("0.###", culture),
            double d => d.ToString("0.###", culture),
            _ => value.ToString() ?? string.Empty
        };
    }

    public static bool TryParseInputText(PlcTag tag, string text, out object? value)
    {
        return TryParseInputText(tag, text, CultureInfo.CurrentCulture, out value);
    }

    public static bool TryParseInputText(PlcTag tag, string text, CultureInfo culture, out object? value)
    {
        ArgumentNullException.ThrowIfNull(tag);

        value = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string normalizedText = text.Trim();
        if (IsSupportedNumericType(tag.DataType) && !IsValidPartialInput(tag, normalizedText))
        {
            return false;
        }

        if (UsesScaledIntegerDisplay(tag))
        {
            if (!TryParseDecimal(normalizedText, culture, out var decimalValue))
            {
                return false;
            }

            decimal scaledRawValue = decimal.Round(decimalValue * GetScaleFactor(tag.DecimalPlaces), 0, MidpointRounding.AwayFromZero);
            return TryConvertScaledRawValue(tag, scaledRawValue, out value);
        }

        string type = NormalizeType(tag.DataType);
        return type switch
        {
            "real" or "float" => TryParseFloat(normalizedText, culture, out value),
            "double" or "lreal" => TryParseDouble(normalizedText, culture, out value),
            "int" or "int16" => TryParseInt16(normalizedText, out value),
            "uint" or "uint16" or "word" => TryParseUInt16(normalizedText, out value),
            "dint" or "int32" => TryParseInt32(normalizedText, out value),
            "udint" or "uint32" or "dword" => TryParseUInt32(normalizedText, out value),
            "byte" => TryParseByte(normalizedText, out value),
            "bool" => TryParseBool(normalizedText, out value),
            _ => false
        };
    }

    private static string NormalizeType(string dataType) => dataType.Trim().ToLowerInvariant();

    private static bool IsIntegerType(string dataType)
    {
        return NormalizeType(dataType) switch
        {
            "byte" or "int" or "int16" or "uint" or "uint16" or "word" or "dint" or "int32" or "udint" or "uint32" or "dword" => true,
            _ => false
        };
    }

    private static bool IsFloatingPointType(string dataType)
    {
        return NormalizeType(dataType) switch
        {
            "real" or "float" or "double" or "lreal" => true,
            _ => false
        };
    }

    private static bool IsSupportedNumericType(string dataType) => IsIntegerType(dataType) || IsFloatingPointType(dataType);

    private static bool FitsInputLength(PlcTag tag, string text)
    {
        if (tag.MaxInputLength <= 0 || string.IsNullOrEmpty(text) || text == "-")
        {
            return true;
        }

        if (text.Length > tag.MaxInputLength)
        {
            return false;
        }

        bool usesDecimalSeparator = UsesScaledIntegerDisplay(tag) || UsesFixedDecimalDisplay(tag);
        string unsignedText = text.StartsWith('-') ? text[1..] : text;
        string[] parts = unsignedText.Split(['.', ','], StringSplitOptions.None);
        string integerPart = parts[0];
        string fractionalPart = parts.Length > 1 ? parts[1] : string.Empty;

        int signLength = text.StartsWith('-') ? 1 : 0;
        int separatorLength = usesDecimalSeparator ? 1 : 0;
        int maxFractionDigits = usesDecimalSeparator ? tag.DecimalPlaces : 0;
        int maxIntegerDigits = Math.Max(0, tag.MaxInputLength - signLength - separatorLength - maxFractionDigits);

        if (maxIntegerDigits > 0 && integerPart.Length > maxIntegerDigits)
        {
            return false;
        }

        if (usesDecimalSeparator)
        {
            return fractionalPart.Length <= maxFractionDigits;
        }

        return integerPart.Length <= tag.MaxInputLength - signLength;
    }

    private static decimal GetScaleFactor(int decimalPlaces)
    {
        decimal factor = 1m;
        for (int i = 0; i < decimalPlaces; i++)
        {
            factor *= 10m;
        }

        return factor;
    }

    private static bool TryConvertToDecimal(object value, out decimal decimalValue)
    {
        switch (value)
        {
            case byte byteValue:
                decimalValue = byteValue;
                return true;
            case short shortValue:
                decimalValue = shortValue;
                return true;
            case ushort ushortValue:
                decimalValue = ushortValue;
                return true;
            case int intValue:
                decimalValue = intValue;
                return true;
            case uint uintValue:
                decimalValue = uintValue;
                return true;
            case long longValue:
                decimalValue = longValue;
                return true;
            case ulong ulongValue:
                decimalValue = ulongValue;
                return true;
            case float floatValue:
                decimalValue = (decimal)floatValue;
                return true;
            case double doubleValue:
                decimalValue = (decimal)doubleValue;
                return true;
            case decimal rawDecimalValue:
                decimalValue = rawDecimalValue;
                return true;
            default:
                decimalValue = 0m;
                return false;
        }
    }

    private static bool TryParseDecimal(string text, CultureInfo culture, out decimal value)
    {
        const NumberStyles Styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;

        if (decimal.TryParse(text, Styles, culture, out value))
        {
            return true;
        }

        if (decimal.TryParse(text, Styles, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }

        string invariantText = text.Replace(',', '.');
        return decimal.TryParse(invariantText, Styles, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryConvertScaledRawValue(PlcTag tag, decimal scaledRawValue, out object? value)
    {
        string type = NormalizeType(tag.DataType);
        value = null;

        switch (type)
        {
            case "byte":
                if (scaledRawValue < byte.MinValue || scaledRawValue > byte.MaxValue)
                {
                    return false;
                }
                value = (byte)scaledRawValue;
                return true;
            case "int":
            case "int16":
                if (scaledRawValue < short.MinValue || scaledRawValue > short.MaxValue)
                {
                    return false;
                }
                value = (short)scaledRawValue;
                return true;
            case "uint":
            case "uint16":
            case "word":
                if (scaledRawValue < ushort.MinValue || scaledRawValue > ushort.MaxValue)
                {
                    return false;
                }
                value = (ushort)scaledRawValue;
                return true;
            case "dint":
            case "int32":
                if (scaledRawValue < int.MinValue || scaledRawValue > int.MaxValue)
                {
                    return false;
                }
                value = (int)scaledRawValue;
                return true;
            case "udint":
            case "uint32":
            case "dword":
                if (scaledRawValue < uint.MinValue || scaledRawValue > uint.MaxValue)
                {
                    return false;
                }
                value = (uint)scaledRawValue;
                return true;
            default:
                return false;
        }
    }

    private static bool TryParseFloat(string text, CultureInfo culture, out object? value)
    {
        if (float.TryParse(text, NumberStyles.Float, culture, out float parsedValue) ||
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out parsedValue))
        {
            value = parsedValue;
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryParseDouble(string text, CultureInfo culture, out object? value)
    {
        if (double.TryParse(text, NumberStyles.Float, culture, out double parsedValue) ||
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out parsedValue))
        {
            value = parsedValue;
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryParseInt16(string text, out object? value)
    {
        if (short.TryParse(text, out short parsedValue))
        {
            value = parsedValue;
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryParseUInt16(string text, out object? value)
    {
        if (ushort.TryParse(text, out ushort parsedValue))
        {
            value = parsedValue;
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryParseInt32(string text, out object? value)
    {
        if (int.TryParse(text, out int parsedValue))
        {
            value = parsedValue;
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryParseUInt32(string text, out object? value)
    {
        if (uint.TryParse(text, out uint parsedValue))
        {
            value = parsedValue;
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryParseByte(string text, out object? value)
    {
        if (byte.TryParse(text, out byte parsedValue))
        {
            value = parsedValue;
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryParseBool(string text, out object? value)
    {
        if (bool.TryParse(text, out bool parsedValue))
        {
            value = parsedValue;
            return true;
        }

        value = null;
        return false;
    }
}
