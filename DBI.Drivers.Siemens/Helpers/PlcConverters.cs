using System.Globalization;

namespace DBI.Drivers.Siemens;

public static class PlcConverters
{
    public static string ResolveAddress(string address)
    {
        if (string.IsNullOrWhiteSpace(address)) return address;

        var normalized = address.Trim().ToUpperInvariant();
        if (normalized.StartsWith("VD", StringComparison.Ordinal))
        {
            return $"DB1.DBD{normalized[2..]}";
        }
        if (normalized.StartsWith("VW", StringComparison.Ordinal))
        {
            return $"DB1.DBW{normalized[2..]}";
        }
        if (normalized.StartsWith("VB", StringComparison.Ordinal))
        {
            return $"DB1.DBB{normalized[2..]}";
        }
        if (normalized.StartsWith('V'))
        {
            if (normalized.Length > 1 && char.IsDigit(normalized[1]))
            {
                return $"DB1.DBX{normalized[1..]}";
            }
        }
        return address;
    }

    public static void ParseAddress(string input, out PlcAreaType areaType, out int areaNumber, out int offset, out int bitNumber)
    {
        ParseAddress(input, null, out areaType, out areaNumber, out offset, out bitNumber);
    }

    public static void ParseAddress(string input, string? dataType, out PlcAreaType areaType, out int areaNumber, out int offset, out int bitNumber)
    {
        areaType = PlcAreaType.Memory;
        areaNumber = 0;
        offset = 0;
        bitNumber = -1;

        if (string.IsNullOrWhiteSpace(input))
        {
            throw new FormatException("PLC address is empty.");
        }

        var normalized = input.Trim().ToUpperInvariant();
        var areaPrefix = normalized[0];
        bool isBoolType = !string.IsNullOrWhiteSpace(dataType)
            && dataType.Trim().Equals("bool", StringComparison.OrdinalIgnoreCase);

        if (areaPrefix == 'V')
        {
            areaType = PlcAreaType.DataBlock;
            areaNumber = 1;

            string numericPart;
            bool hasExplicitSize = false;
            bool canHaveBit = true;

            if (normalized.StartsWith("VD", StringComparison.Ordinal))
            {
                numericPart = normalized[2..];
                hasExplicitSize = true;
            }
            else if (normalized.StartsWith("VW", StringComparison.Ordinal))
            {
                numericPart = normalized[2..];
                hasExplicitSize = true;
            }
            else if (normalized.StartsWith("VB", StringComparison.Ordinal))
            {
                numericPart = normalized[2..];
                hasExplicitSize = true;
            }
            else
            {
                numericPart = normalized[1..];
            }

            if (canHaveBit && !hasExplicitSize)
            {
                var parts = numericPart.Split('.');
                if (parts.Length > 2)
                {
                    throw new FormatException($"Invalid V-memory address '{input}'.");
                }

                offset = ParseNonNegative(parts[0], input);
                if (parts.Length > 1)
                {
                    bitNumber = ParseBit(parts[1], input);
                }
                else if (isBoolType)
                {
                    throw new FormatException($"Bool address '{input}' must specify bit number (e.g. V100.0).");
                }
            }
            else
            {
                if (isBoolType)
                {
                    throw new FormatException($"Bool address '{input}' must specify bit number (e.g. V100.0).");
                }
                offset = ParseNonNegative(numericPart, input);
            }

            return;
        }

        if (areaPrefix == 'C')
        {
            areaType = PlcAreaType.Counter;
            areaNumber = 0;
            offset = ParseNonNegative(normalized[1..], input);
            return;
        }

        if (areaPrefix == 'T' && normalized.Length > 1 && char.IsDigit(normalized[1]))
        {
            areaType = PlcAreaType.Timer;
            areaNumber = 0;
            offset = ParseNonNegative(normalized[1..], input);
            return;
        }

        if (normalized.StartsWith("DB", StringComparison.Ordinal))
        {
            areaType = PlcAreaType.DataBlock;
            var dotIndex = normalized.IndexOf('.');
            if (dotIndex <= 2)
            {
                throw new FormatException($"Invalid DB address: '{input}'.");
            }

            areaNumber = ParseNonNegative(normalized[2..dotIndex], input);
            var rest = normalized[(dotIndex + 1)..];
            if (rest.Length < 4 || !rest.StartsWith("DB", StringComparison.Ordinal))
            {
                throw new FormatException($"Invalid DB address: '{input}'.");
            }

            char sizeCode = rest[2];
            var addressPart = rest[3..];
            if (sizeCode == 'X')
            {
                var parts = addressPart.Split('.');
                if (parts.Length > 2)
                {
                    throw new FormatException($"Invalid DB address: '{input}'.");
                }

                offset = ParseNonNegative(parts[0], input);
                if (parts.Length > 1)
                {
                    bitNumber = ParseBit(parts[1], input);
                }
                else if (isBoolType)
                {
                    throw new FormatException($"Bool address '{input}' must specify bit number (e.g. DB1.DBX100.0).");
                }
            }
            else if (sizeCode is 'B' or 'W' or 'D')
            {
                if (isBoolType)
                {
                    throw new FormatException($"Bool address '{input}' must specify bit number (e.g. DB1.DBX100.0).");
                }

                offset = ParseNonNegative(addressPart, input);
            }
            else
            {
                throw new FormatException($"Invalid DB address: '{input}'.");
            }

            return;
        }

        areaType = areaPrefix switch
        {
            'M' => PlcAreaType.Memory,
            'I' or 'E' => PlcAreaType.Input,
            'Q' or 'A' => PlcAreaType.Output,
            _ => throw new FormatException($"Unsupported PLC address: '{input}'.")
        };

        if (normalized.Length > 1 && char.IsLetter(normalized[1]))
        {
            char sizeCode = normalized[1];
            if (sizeCode is not ('B' or 'W' or 'D' or 'L' or 'I' or 'Q'))
            {
                throw new FormatException($"Unsupported PLC address: '{input}'.");
            }

            offset = ParseNonNegative(normalized[2..], input);
            return;
        }

        var bitParts = normalized[1..].Split('.');
        if (bitParts.Length > 2)
        {
            throw new FormatException($"Invalid PLC address: '{input}'.");
        }

        offset = ParseNonNegative(bitParts[0], input);
        if (bitParts.Length > 1)
        {
            bitNumber = ParseBit(bitParts[1], input);
        }
    }

    private static int ParseNonNegative(string text, string originalInput)
    {
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value < 0)
        {
            throw new FormatException($"Invalid numeric part in PLC address '{originalInput}'.");
        }

        return value;
    }

    private static int ParseBit(string text, string originalInput)
    {
        int bit = ParseNonNegative(text, originalInput);
        if (bit > 7)
        {
            throw new FormatException($"Bit number must be 0-7 in PLC address '{originalInput}'.");
        }

        return bit;
    }
}
