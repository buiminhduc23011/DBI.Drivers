using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using DBI.Drivers.Core;

namespace DBI.Drivers.Fanuc;

internal static class FocasRecord
{
    public static (string Name, int Size) Layout(FocasFunction function) => function switch
    {
        FocasFunction.SystemInfo => ("cnc_sysinfo", 18),
        FocasFunction.Status => ("cnc_statinfo", 18),
        FocasFunction.ActualFeed => ("cnc_actf", 8),
        FocasFunction.ActualSpindle => ("cnc_acts", 8),
        _ => throw new ArgumentOutOfRangeException(nameof(function))
    };

    public static FocasSystemInfo Identify(ReadOnlySpan<byte> record, FocasConfiguration expected)
    {
        // ODBSYS precedes ODBST. A 15-series controller has a different status layout.
        ushort extra = BinaryPrimitives.ReadUInt16LittleEndian(record);
        var machine = expected.Machine == FocasMachine.Machining ? " M"u8 : " T"u8;
        if (extra >> 8 != (int)expected.Model || (extra & 2) == 0 ||
            !record[4..6].SequenceEqual(" 0"u8) || !record[6..8].SequenceEqual(machine))
            throw PlcException.Unsupported("FOCAS controller or path type does not match the selected 0i profile.");

        short max = BinaryPrimitives.ReadInt16LittleEndian(record[2..]);
        string series = Code(record[8..12]);
        string version = Code(record[12..16]);
        if (!int.TryParse(Encoding.ASCII.GetString(record[16..18]), NumberStyles.AllowLeadingWhite,
            CultureInfo.InvariantCulture, out int axes) || axes < 1 || axes > max)
            throw PlcException.Frame("Invalid FOCAS axis count.");
        return new(expected.Model, expected.Machine, series, version, axes, max);
    }

    static string Code(ReadOnlySpan<byte> value)
    {
        if (value.ContainsAnyExceptInRange((byte)32, (byte)126) || value.Trim((byte)32).IsEmpty)
            throw PlcException.Frame("Invalid FOCAS identity code.");
        return Encoding.ASCII.GetString(value);
    }

    public static (FocasFunction Group, int Offset) Resolve(PlcTagRequest tag)
    {
        if (string.IsNullOrWhiteSpace(tag.Id) || tag.Id.Length > 256)
            throw PlcException.Address("A stable tag ID is required.");
        if (tag.Count != 1 || tag.ByteOrder != ByteOrder.Device || tag.WordOrder != WordOrder.Device || tag.Text != null)
            throw PlcException.Unsupported("FOCAS fields are scalars with a fixed native layout.");
        (FocasFunction group, int offset) = tag.Address switch
        {
            "status.hdck" => (FocasFunction.Status, 0),
            "status.aut" => (FocasFunction.Status, 4),
            "status.run" => (FocasFunction.Status, 6),
            "status.motion" => (FocasFunction.Status, 8),
            "status.mstb" => (FocasFunction.Status, 10),
            "status.emergency" => (FocasFunction.Status, 12),
            "status.alarm" => (FocasFunction.Status, 14),
            "status.edit" => (FocasFunction.Status, 16),
            "actual.feed" => (FocasFunction.ActualFeed, 4),
            "actual.spindle" => (FocasFunction.ActualSpindle, 4),
            _ => throw PlcException.Address("Unknown FOCAS field.")
        };
        if (tag.DataType != (group == FocasFunction.Status ? PlcDataType.Int16 : PlcDataType.Int32))
            throw PlcException.Conversion("Incorrect FOCAS field type.");
        return (group, offset);
    }

    public static object Decode(FocasFunction group, ReadOnlySpan<byte> bytes, int offset)
    {
        if (group == FocasFunction.Status) return BinaryPrimitives.ReadInt16LittleEndian(bytes[offset..]);
        return BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]);
    }
}
