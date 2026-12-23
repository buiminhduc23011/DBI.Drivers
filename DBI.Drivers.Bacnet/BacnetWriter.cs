using System.Text;
using DBI.Drivers.Core;
using static System.Buffers.Binary.BinaryPrimitives;

namespace DBI.Drivers.Bacnet;

internal sealed class BacnetWriter
{
    const int Header = 6;
    internal const int MaxApdu = 480;
    internal const byte Subscribe = 5, Read = 12, ReadMultiple = 14, Write = 15;
    readonly List<byte> _data = new(Header + MaxApdu);

    BacnetWriter(byte invoke, byte service)
    {
        // Original-Unicast-NPDU. Normal priority, expecting a reply, no segmentation, 480 octets.
        _data.AddRange(new byte[] { 0x81, 0x0A, 0, 0, 1, 4, 0, 3, invoke, service });
    }

    byte[] Finish()
    {
        if (_data.Count > Header + MaxApdu) throw PlcException.Capacity("BACnet APDU exceeds 480 octets.");
        var frame = _data.ToArray();
        WriteUInt16BigEndian(frame.AsSpan(2), (ushort)frame.Length);
        return frame;
    }

    void Unsigned(byte prefix, uint value)
    {
        int length = value switch { <= 0xFF => 1, <= 0xFFFF => 2, <= 0xFFFFFF => 3, _ => 4 };
        Number(prefix, value, length);
    }

    void Number(byte prefix, ulong bits, int length)
    {
        if (length <= 4) _data.Add((byte)(prefix | length));
        else { _data.Add((byte)(prefix | 5)); _data.Add((byte)length); }
        for (int i = length - 1; i >= 0; i--) _data.Add((byte)(bits >> (8 * i)));
    }

    void StringField(byte prefix, byte[] value, byte? leading = null)
    {
        int length = value.Length + (leading == null ? 0 : 1);
        if (length > 254) throw PlcException.Capacity("BACnet string field exceeds 254 octets.");
        _data.Add((byte)(prefix | Math.Min(length, 5)));
        if (length >= 254) _data.AddRange(new byte[] { 254, 0, 254 });
        else if (length >= 5) _data.Add((byte)length);
        if (leading is byte b) _data.Add(b);
        _data.AddRange(value);
    }

    void Application(BacnetValue value)
    {
        switch (value.Type, value.Data)
        {
            case (BacnetType.Null, null): _data.Add(0); break;
            case (BacnetType.Boolean, bool b): _data.Add(b ? (byte)0x11 : (byte)0x10); break;
            case (BacnetType.Unsigned, uint u): Unsigned(0x20, u); break;
            case (BacnetType.Signed, int s):
                int size = s switch
                {
                    >= -128 and < 128 => 1, >= -32768 and < 32768 => 2,
                    >= -8388608 and < 8388608 => 3, _ => 4
                };
                Number(0x30, unchecked((uint)s), size);
                break;
            case (BacnetType.Real, float f) when float.IsFinite(f): Number(0x40, BitConverter.SingleToUInt32Bits(f), 4); break;
            case (BacnetType.Double, double d) when double.IsFinite(d): Number(0x50, BitConverter.DoubleToUInt64Bits(d), 8); break;
            case (BacnetType.OctetString, byte[] bytes): StringField(0x60, bytes); break;
            case (BacnetType.CharacterString, string text) when text.Length <= 253:
                try { StringField(0x70, new UTF8Encoding(false, true).GetBytes(text), 0); }
                catch (EncoderFallbackException) { throw PlcException.Conversion("Invalid BACnet UTF-8 string."); }
                break;
            case (BacnetType.BitString, BacnetBits bits) when bits.Data != null && bits.BitCount is >= 0 and <= 2024 &&
                    bits.Data.Length == (bits.BitCount + 7) / 8:
                byte unused = (byte)(bits.Data.Length * 8 - bits.BitCount);
                if (unused > 0 && (bits.Data[^1] & ((1 << unused) - 1)) != 0)
                    throw PlcException.Conversion("Nonzero BACnet bit padding.");
                StringField(0x80, bits.Data, unused);
                break;
            case (BacnetType.Enumerated, uint e): Unsigned(0x90, e); break;
            case (BacnetType.ObjectIdentifier, BacnetObjectId id): Number(0xC0, id.Packed, 4); break;
            default: throw PlcException.Conversion("Unsupported or invalid BACnet application value.");
        }
    }

    void Reference(BacnetProperty property)
    {
        Number(0x08, property.Object.Packed, 4);
        Unsigned(0x18, property.Identifier);
        if (property.ArrayIndex is uint index) Unsigned(0x28, index);
    }

    internal static byte[] ReadProperty(byte invoke, BacnetProperty property)
    {
        var writer = new BacnetWriter(invoke, Read);
        writer.Reference(property);
        return writer.Finish();
    }

    internal static byte[] Multiple(byte invoke, IReadOnlyList<BacnetProperty> properties)
    {
        var writer = new BacnetWriter(invoke, ReadMultiple);
        foreach (var group in properties.GroupBy(p => p.Object))
        {
            writer.Number(0x08, group.Key.Packed, 4);
            writer._data.Add(0x1E);
            foreach (var property in group)
            {
                writer.Unsigned(0x08, property.Identifier);
                if (property.ArrayIndex is uint index) writer.Unsigned(0x18, index);
            }
            writer._data.Add(0x1F);
        }
        return writer.Finish();
    }

    internal static byte[] WriteProperty(byte invoke, BacnetProperty property, BacnetValue value, byte? priority)
    {
        if (priority is 0 or 6 or > 16)
            throw PlcException.Address("Use a command priority of 1..16 except reserved level 6.");
        if (value.Type == BacnetType.Null && priority == null)
            throw PlcException.Address("Specify the priority to relinquish.");
        var writer = new BacnetWriter(invoke, Write);
        writer.Reference(property);
        writer._data.Add(0x3E);
        writer.Application(value);
        writer._data.Add(0x3F);
        if (priority is byte level) writer.Unsigned(0x48, level);
        return writer.Finish();
    }

    internal static byte[] Subscription(byte invoke, uint processId, BacnetObjectId target, uint? lifetime)
    {
        var writer = new BacnetWriter(invoke, Subscribe);
        writer.Unsigned(0x08, processId);
        writer.Number(0x18, target.Packed, 4);
        if (lifetime is uint seconds)
        {
            writer.Number(0x28, 0, 1); // Unconfirmed COV notifications only.
            writer.Unsigned(0x38, seconds);
        }
        return writer.Finish();
    }
}
