using System.Globalization;

namespace DBI.Drivers.Siemens;

public static class SiemensS7ValueCodec
{
    public static object? ParseValueFromBuffer(byte[] buffer, int byteOffset, int bitOffset, string type, int length, PlcAreaType areaType)
    {
        if (areaType == PlcAreaType.Counter || areaType == PlcAreaType.Timer)
        {
            if (byteOffset < 0 || byteOffset + 1 >= buffer.Length)
            {
                return null;
            }

            return (ushort)((buffer[byteOffset] << 8) | buffer[byteOffset + 1]);
        }

        if (byteOffset < 0 || byteOffset >= buffer.Length)
        {
            return null;
        }

        type = (type ?? string.Empty).Trim().ToLowerInvariant();

        int requiredLength = type switch
        {
            "bool" => 1,
            "byte" => 1,
            "int" or "int16" or "uint" or "uint16" or "word" => 2,
            "dint" or "int32" or "udint" or "uint32" or "dword" or "real" or "float" => 4,
            "lreal" or "double" => 8,
            "string" => length + 2,
            _ => 1
        };

        if (byteOffset + requiredLength > buffer.Length)
        {
            return null;
        }

        try
        {
            return type switch
            {
                "bool" => ((buffer[byteOffset] >> (bitOffset >= 0 ? bitOffset : 0)) & 0x01) == 1,
                "byte" => buffer[byteOffset],
                "int" or "int16" => PlcTypeConverter.ToInt16(buffer, byteOffset),
                "uint" or "uint16" or "word" => PlcTypeConverter.ToUInt16(buffer, byteOffset),
                "dint" or "int32" => PlcTypeConverter.ToInt32(buffer, byteOffset),
                "udint" or "uint32" or "dword" => PlcTypeConverter.ToUInt32(buffer, byteOffset),
                "real" or "float" => PlcTypeConverter.ToSingle(buffer, byteOffset),
                "lreal" or "double" => PlcTypeConverter.ToDouble(buffer, byteOffset),
                "string" => PlcTypeConverter.S7StringFromByteArray(buffer, byteOffset, length),
                _ => null
            };
        }
        catch
        {
            return null;
        }
    }

    public static object? ConvertWriteValue(object value, PlcTag tag)
    {
        if (tag.DataType.Equals("string", StringComparison.OrdinalIgnoreCase))
        {
            var text = value?.ToString() ?? string.Empty;
            if (tag.Length > 0 && text.Length > tag.Length)
            {
                text = text[..tag.Length];
            }

            return PlcTypeConverter.S7StringToByteArray(text, tag.Length);
        }

        var type = tag.DataType.Trim().ToLowerInvariant();
        return type switch
        {
            "bool" => value is bool bv ? bv : bool.TryParse(value?.ToString(), out var bo) ? bo : null,
            "byte" => value is byte by ? by : byte.TryParse(value?.ToString(), out var b) ? b : null,
            "int" or "int16" => value is short sv ? sv : short.TryParse(value?.ToString(), out var i16) ? i16 : null,
            "uint" or "uint16" or "word" => value is ushort usv ? usv : ushort.TryParse(value?.ToString(), out var ui16) ? ui16 : null,
            "dint" or "int32" => value is int iv ? iv : int.TryParse(value?.ToString(), out var i32) ? i32 : null,
            "udint" or "uint32" or "dword" => value is uint uiv ? uiv : uint.TryParse(value?.ToString(), out var ui32) ? ui32 : null,
            "real" or "float" => value is float fv ? fv : TryParseFloat(value?.ToString(), out var f) ? f : null,
            "lreal" or "double" => value is double dv ? dv : TryParseDouble(value?.ToString(), out var d) ? d : null,
            _ => null
        };
    }

    private static bool TryParseFloat(string? text, out float value)
    {
        return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            || float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value);
    }

    private static bool TryParseDouble(string? text, out double value)
    {
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            || double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value);
    }
}
