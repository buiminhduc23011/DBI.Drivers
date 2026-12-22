using System.Globalization;
using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;
using DBI.Drivers.Core.Transport;

namespace DBI.Drivers.Keyence;

internal static class HostLinkCodec
{
    internal static byte[] Request(RegisterLocation location, int count, ushort[]? values)
    {
        var text = new StringBuilder(values == null ? "RD" : "WR");
        if (count > 1) text.Append('S');
        text.Append(' ').Append(KeyenceAddress.HostName(location));
        if (count > 1) text.Append(' ').Append(count.ToString(CultureInfo.InvariantCulture));
        if (values != null)
            foreach (ushort value in values)
                text.Append(' ').Append(value.ToString(location.Bits ? "D1" : "D5", CultureInfo.InvariantCulture));
        return Encoding.ASCII.GetBytes(text.Append('\r').ToString());
    }

    internal static async Task<ushort[]> ExchangeAsync(WireExchange io, byte[] request, bool bits, int readCount)
    {
        await io.SendAsync(request).ConfigureAwait(false);
        var line = await io.ReadLineAsync(256, "\r\n"u8.ToArray()).ConfigureAwait(false);
        string reply = Encoding.ASCII.GetString(line);
        if (reply.Length == 2 && reply[0] == 'E' && char.IsAsciiDigit(reply[1]))
            throw PlcException.Device((uint)(reply[1] - '0'), "KV Host Link " + reply);
        if (readCount == 0)
        {
            if (reply != "OK") throw PlcException.Frame("Expected KV write acknowledgment.");
            return [];
        }
        var fields = reply.Split(' ');
        if (fields.Length != readCount) throw PlcException.Frame("Unexpected KV field count.");
        var values = new ushort[readCount];
        for (int i = 0; i < readCount; i++)
        {
            if (fields[i].Length != (bits ? 1 : 5) || !fields[i].All(char.IsAsciiDigit) ||
                !ushort.TryParse(fields[i], NumberStyles.None, CultureInfo.InvariantCulture, out values[i]) ||
                bits && values[i] > 1)
                throw PlcException.Frame("Invalid KV response value.");
        }
        return values;
    }
}
