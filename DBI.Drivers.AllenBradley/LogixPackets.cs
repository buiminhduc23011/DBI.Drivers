using DBI.Drivers.Core;
using DBI.Drivers.EtherNetIP;
using static System.Buffers.Binary.BinaryPrimitives;

namespace DBI.Drivers.AllenBradley;

internal static class LogixPackets
{
    // PM020D p.32. Offsets are relative to the count field and measured in bytes.
    public static byte[] Pack(IReadOnlyList<LogixTag> group, int max)
    {
        var data = new byte[2 + group.Sum(t => t.ReadSize + 2)];
        WriteUInt16LittleEndian(data, (ushort)group.Count);
        int offset = 2 + 2 * group.Count;
        for (int i = 0; i < group.Count; i++)
        {
            WriteUInt16LittleEndian(data.AsSpan(2 + i * 2), (ushort)offset);
            byte[] read = group[i].ReadRequest(max);
            read.CopyTo(data, offset);
            offset += read.Length;
        }
        return new CipRequest(0x0a, CipPath.Logical(2, 1), data).Encode(max);
    }

    public static CipResponse[] Unpack(CipResponse response, int count)
    {
        if (response.GeneralStatus is not (0 or 0x1e)) throw new PlcException(response.Error!);
        var data = response.Data.Span;
        int header = 2 + 2 * count;
        if (data.Length < header || ReadUInt16LittleEndian(data) != count || ReadUInt16LittleEndian(data[2..]) != header)
            throw PlcException.Frame("Wrong Logix service count or first offset.");
        var replies = new CipResponse[count];
        for (int i = 0; i < count; i++)
        {
            int start = ReadUInt16LittleEndian(data[(2 + i * 2)..]);
            int end = i == count - 1 ? data.Length : ReadUInt16LittleEndian(data[(4 + i * 2)..]);
            if (start < header || end < start + 4 || end > data.Length)
                throw PlcException.Frame("Invalid Logix service reply offsets.");
            replies[i] = CipResponse.Parse(data[start..end], 0x4c, false);
        }
        if ((response.GeneralStatus == 0x1e) != replies.Any(r => !r.IsSuccess))
            throw PlcException.Frame("Inconsistent multiple service status.");
        return replies;
    }
}
