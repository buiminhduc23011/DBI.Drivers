using System.Text;
using DBI.Drivers.Core;

namespace DBI.Drivers.EtherNetIP;

/// <summary>Immutable word-aligned CIP request path. Supports short logical and ANSI symbolic segments.</summary>
public sealed class CipPath
{
    readonly byte[] _bytes;
    public int ByteCount => _bytes.Length;
    public byte[] ToArray() => (byte[])_bytes.Clone();

    CipPath(byte[] bytes)
    {
        if (bytes.Length > 510) throw PlcException.Address("CIP path exceeds 255 words.");
        _bytes = bytes;
    }

    public static CipPath Logical(ushort classId, ushort instance, ushort? attribute = null)
    {
        if (classId == 0) throw PlcException.Address("Class ID zero is reserved.");
        byte[] path = [.. LogicalSegment(0x20, classId), .. LogicalSegment(0x24, instance)];
        return attribute == null ? new(path) : new([.. path, .. LogicalSegment(0x30, attribute.Value)]);
    }

    public static CipPath Symbol(string name) => new(SymbolSegment(name));
    public CipPath Member(string name) => new([.. _bytes, .. SymbolSegment(name)]);
    public CipPath Element(uint index) => new([.. _bytes, .. LogicalSegment(0x28, index)]);

    static byte[] LogicalSegment(byte kind, uint value) => value switch
    {
        <= 255 => [kind, (byte)value],
        <= 65535 => [(byte)(kind + 1), 0, (byte)value, (byte)(value >> 8)],
        _ => [(byte)(kind + 2), 0, (byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24)]
    };

    static byte[] SymbolSegment(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 255 || name.Any(c => c is < ' ' or > '~'))
            throw PlcException.Address("Expected 1..255 printable ASCII characters.");
        var segment = new byte[2 + name.Length + (name.Length & 1)];
        segment[0] = 0x91;
        segment[1] = (byte)name.Length;
        Encoding.ASCII.GetBytes(name, segment.AsSpan(2));
        return segment;
    }
}
