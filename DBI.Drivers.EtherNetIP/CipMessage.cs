using System.Buffers.Binary;
using DBI.Drivers.Core;

namespace DBI.Drivers.EtherNetIP;

public sealed record CipRequest(byte Service, CipPath Path, ReadOnlyMemory<byte> Data = default)
{
    internal byte[] Encode(int max)
    {
        if (Service is 0 or >= 0x80) throw PlcException.Unsupported("Expected CIP request service.");
        ArgumentNullException.ThrowIfNull(Path);
        if (Data.Length > max - Path.ByteCount - 2) throw PlcException.Capacity("CIP request exceeds configured UCMM limit.");
        return [Service, (byte)(Path.ByteCount / 2), .. Path.ToArray(), .. Data.Span];
    }
}

public sealed record CipResponse(byte ReplyService, byte GeneralStatus, IReadOnlyList<ushort> AdditionalStatus,
    ReadOnlyMemory<byte> Data, bool RouteError = false)
{
    public bool IsSuccess => GeneralStatus == 0;

    public PlcError? Error => IsSuccess ? null : new(PlcErrorKind.Device,
        (RouteError ? "CIP routing error " : "CIP status ") + $"0x{GeneralStatus:X2}" +
        string.Concat(AdditionalStatus.Select(word => $" 0x{word:X4}")), GeneralStatus);

    internal static CipResponse Parse(ReadOnlySpan<byte> source, byte service, bool routed)
    {
        if (source.Length < 4 || source[1] != 0) throw PlcException.Frame("Invalid CIP reply header.");
        int extra = source[3];
        if (4 + extra * 2 > source.Length || source[2] == 0 && extra > 0)
            throw PlcException.Frame("Invalid CIP additional status length.");

        // UCMM success returns the embedded service reply. A router can itself reject Unconnected Send.
        bool routeError = source[0] != (service | 0x80);
        if (routeError && (!routed || source[0] != 0xd2 || source[2] == 0))
            throw PlcException.Frame("Unexpected CIP reply service.");
        var words = new ushort[extra];
        for (int i = 0; i < words.Length; i++)
            words[i] = BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(4 + i * 2));
        return new(source[0], source[2], Array.AsReadOnly(words), source[(4 + 2 * extra)..].ToArray(), routeError);
    }
}
