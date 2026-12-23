using System.Globalization;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;

namespace DBI.Drivers.Fatek;

internal static class FbsAddress
{
    public static RegisterLocation Resolve(FbsOptions options, PlcTagRequest tag, int units, bool write)
    {
        string address = tag.Address.ToUpperInvariant();
        int separator = 0;
        while (separator < address.Length && char.IsAsciiLetterUpper(address[separator])) separator++;
        string area = address[..separator];
        var number = address.AsSpan(separator);
        bool data = area is "R" or "D";
        if (number.Length == 0 || number.Length > (data ? 5 : 4) ||
            number.ContainsAnyExceptInRange('0', '9') ||
            !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int start))
            throw PlcException.Address("Use a decimal FBs address.");
        bool packed = area is "WX" or "WY" or "WM" or "WS";
        bool bits = !packed && !data && area is not ("RT" or "RC");
        int stride = packed ? 16 : 1;
        int end = start + units * stride - 1;
        if (packed && start % 8 != 0)
            throw PlcException.Address("FBs packed contacts must start at a multiple of eight.");

        bool valid = area switch
        {
            "X" or "WX" => !write && end < options.InputCount,
            "Y" or "WY" => end < options.OutputCount,
            "M" or "WM" => end <= 1911,
            "S" or "WS" => end <= 999,
            "C" or "T" or "RT" => !write && end <= 255,
            "RC" => !write && end <= 199,
            "R" => end <= 3839 || !write && start >= 5000 && end <= 8071,
            "D" => end <= 3999,
            _ => false
        };
        if (!valid || (tag.DataType == PlcDataType.Bool) != bits)
            throw PlcException.Address("FBs-20MC range, access or addressing unit is invalid.");
        if ((area is "RT" or "RC") && tag.DataType is not (PlcDataType.Int16 or PlcDataType.UInt16))
            throw PlcException.Unsupported("Timer and counter values are raw 16-bit words.");
        if (tag.DataType is PlcDataType.Bytes or PlcDataType.String && tag.ByteOrder == ByteOrder.Device)
            throw PlcException.Conversion("Choose a byte order for FBs application data.");
        return new(area, start, bits, stride);
    }
}
