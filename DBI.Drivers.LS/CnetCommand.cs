using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;

namespace DBI.Drivers.LS;

internal sealed record CnetCommand(CnetOptions Options, bool Block, bool Bits, bool Write, int Count)
{
    string Prefix
    {
        get
        {
            char op = Write ? 'w' : 'r';
            if (!Options.UseBcc) op = char.ToUpperInvariant(op);
            return $"{Options.Station:X2}{op}S{(Block ? 'B' : 'S')}";
        }
    }

    public byte[] Encode(string body)
    {
        string frame = "\u0005" + Prefix + body + "\u0004";
        if (Options.UseBcc) frame += $"{Bcc(Encoding.ASCII.GetBytes(frame)):X2}";
        if (frame.Length > 256) throw PlcException.Capacity("Cnet request exceeds 256 bytes.");
        return Encoding.ASCII.GetBytes(frame);
    }

    static int Bcc(ReadOnlySpan<byte> bytes)
    {
        int total = 0;
        foreach (byte b in bytes) total += b;
        return total & 255;
    }

    public async Task<ushort[]> ReceiveAsync(WireExchange io)
    {
        // Read only as far as ETX plus the requested checksum. Any early ETX is caught by Parse.
        var buffer = new byte[256];
        int n = 0, suffix = Options.UseBcc ? 2 : 0;
        while (n < buffer.Length - suffix)
        {
            await io.ReadExactlyAsync(buffer.AsMemory(n, 1)).ConfigureAwait(false);
            if (buffer[n++] != 3) continue;
            if (Options.UseBcc)
            {
                await io.ReadExactlyAsync(buffer.AsMemory(n, 2)).ConfigureAwait(false);
                if (Hex(buffer.AsSpan(n, 2)) != Bcc(buffer.AsSpan(0, n)))
                    throw PlcException.Frame("Wrong Cnet BCC.");
            }
            return Parse(buffer.AsSpan(0, n - 1));
        }
        throw PlcException.Frame("Missing Cnet terminator.");
    }

    ushort[] Parse(ReadOnlySpan<byte> response)
    {
        if (response.Length < 6 || response[0] is not (6 or 0x15) ||
            !response[1..6].SequenceEqual(Encoding.ASCII.GetBytes(Prefix)))
            throw PlcException.Frame("Wrong Cnet station, command or header.");
        var data = response[6..];
        if (response[0] == 0x15)
        {
            if (data.Length != 4) throw PlcException.Frame("Malformed Cnet NAK.");
            throw PlcException.Device(Hex(data), "Cnet command rejected.");
        }
        if (Write)
        {
            if (!data.IsEmpty) throw PlcException.Frame("Extra data in Cnet write ACK.");
            return [];
        }

        bool hasBlocks = !Block || Options.BlockReply == CnetBlockReply.WithBlockCount;
        int size = Bits ? 1 : 2;
        int expected = (hasBlocks ? 2 : 0) + (Block ? 2 : Count * 2) + Count * size * 2;
        if (data.Length != expected) throw PlcException.Frame("Wrong Cnet data size.");
        if (hasBlocks)
        {
            if (Hex(data[..2]) != (Block ? 1 : Count)) throw PlcException.Frame("Wrong Cnet block count.");
            data = data[2..];
        }
        var values = new ushort[Count];
        for (int i = 0; i < Count; i++)
        {
            if (i == 0 || !Block)
            {
                if (Hex(data[..2]) != (Block ? Count * size : size)) throw PlcException.Frame("Wrong Cnet byte count.");
                data = data[2..];
            }
            values[i] = Hex(data[..(size * 2)]);
            if (Bits && values[i] > 1) throw PlcException.Frame("Invalid Cnet bit.");
            data = data[(size * 2)..];
        }
        return values;
    }

    static ushort Hex(ReadOnlySpan<byte> bytes)
    {
        int value = 0;
        foreach (byte b in bytes)
        {
            int digit = b switch
            {
                >= 48 and <= 57 => b - 48,
                >= 65 and <= 70 => b - 55,
                _ => throw PlcException.Frame("Invalid Cnet hexadecimal field.")
            };
            value = (value << 4) | digit;
        }
        return (ushort)value;
    }
}
