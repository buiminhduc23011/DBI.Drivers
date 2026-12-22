using System.Globalization;
using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;

namespace DBI.Drivers.McProtocol;

internal static class McAscii
{
    internal static byte[] Request(McOptions options, McDevice device, bool bits, int count, ushort[]? values)
    {
        var (name, radix) = device.Code switch
        {
            0xA8 => ("D*", 10), 0x90 => ("M*", 10), 0x92 => ("L*", 10), 0xAF => ("R*", 10),
            0x9C => ("X*", 8), 0x9D => ("Y*", 8), 0xA0 => ("B*", 16), 0xB4 => ("W*", 16),
            _ => throw PlcException.Unsupported("Unsupported ASCII device.")
        };
        string number = Convert.ToString(device.Number, radix).ToUpperInvariant().PadLeft(6, '0');
        if (number.Length != 6) throw PlcException.Address("ASCII address exceeds six digits.");
        string command = values == null ? "0401" : "1401";
        var data = new StringBuilder();
        data.Append(CultureInfo.InvariantCulture,
            $"{options.MonitoringTimer:X4}{command}{(bits ? "0001" : "0000")}{name}{number}{count:X4}");
        if (values != null)
        {
            foreach (ushort value in values)
            {
                if (bits && value > 1) throw PlcException.Conversion("Invalid ASCII bit value.");
                data.Append(value.ToString(bits ? "X1" : "X4", CultureInfo.InvariantCulture));
            }
        }
        var route = options.Route;
        return Encoding.ASCII.GetBytes(FormattableString.Invariant(
            $"5000{route.Network:X2}{route.Pc:X2}{route.ModuleIo:X4}{route.Station:X2}{data.Length:X4}{data}"));
    }

    static ushort Parse(byte[] bytes, int offset, int width)
    {
        int result = 0;
        for (int i = offset; i < offset + width; i++)
        {
            int b = bytes[i];
            int digit = b is >= '0' and <= '9' ? b - '0' : b is >= 'A' and <= 'F' ? b - 'A' + 10 : -1;
            if (digit < 0) throw PlcException.Frame("Expected uppercase hexadecimal ASCII.");
            result = result * 16 + digit;
        }
        return (ushort)result;
    }

    internal static async Task<ushort[]> RoundTripAsync(WireExchange io, byte[] request, bool bits, int count)
    {
        await io.SendAsync(request).ConfigureAwait(false);
        var header = new byte[22];
        await io.ReadExactlyAsync(header).ConfigureAwait(false);
        if (!header.AsSpan(0, 4).SequenceEqual("D000"u8) || !header.AsSpan(4, 10).SequenceEqual(request.AsSpan(4, 10)))
            throw PlcException.Frame("Unexpected ASCII subheader or route.");
        int length = Parse(header, 14, 4);
        ushort code = Parse(header, 18, 4);
        if (code != 0)
        {
            if (length == 22)
            {
                var detail = new byte[18];
                await io.ReadExactlyAsync(detail).ConfigureAwait(false);
                if (!detail.AsSpan(0, 10).SequenceEqual(request.AsSpan(4, 10)) ||
                    !detail.AsSpan(10).SequenceEqual(request.AsSpan(22, 8)))
                    throw PlcException.Frame("ASCII error command or route mismatch.");
            }
            else if (length != 4) throw PlcException.Frame("Invalid ASCII error length.");
            throw PlcException.Device(code, $"MC end code 0x{code:X4}.");
        }
        int width = bits ? 1 : 4;
        if (length != 4 + width * count) throw PlcException.Frame("Invalid ASCII response length.");
        var payload = new byte[length - 4];
        await io.ReadExactlyAsync(payload).ConfigureAwait(false);
        var values = new ushort[count];
        for (int i = 0; i < count; i++)
        {
            values[i] = Parse(payload, i * width, width);
            if (bits && values[i] > 1) throw PlcException.Frame("Invalid ASCII bit value.");
        }
        return values;
    }
}
