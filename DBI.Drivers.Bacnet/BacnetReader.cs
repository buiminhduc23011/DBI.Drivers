using System.Text;
using DBI.Drivers.Core;
using static System.Buffers.Binary.BinaryPrimitives;

namespace DBI.Drivers.Bacnet;

internal readonly record struct PropertyResult(BacnetValue? Value, PlcError? Error = null);

/// <summary>Strictly bounded unsegmented APDUs for a directly attached BACnet/IP peer.</summary>
internal sealed class BacnetReader
{
    readonly ReadOnlyMemory<byte> _message;
    int _cursor;
    int Left => _message.Length - _cursor;
    byte Peek => Left > 0 ? _message.Span[_cursor] : throw PlcException.Frame("Incomplete BACnet APDU.");
    byte Take() { byte b = Peek; _cursor++; return b; }
    void Expect(byte tag)
    {
        if (Take() != tag) throw PlcException.Frame("Unexpected BACnet tag or service.");
    }
    internal void End()
    {
        if (Left != 0) throw PlcException.Frame("Trailing BACnet data.");
    }

    ReadOnlySpan<byte> Field(int count)
    {
        if (count < 0 || count > Left) throw PlcException.Frame("Invalid BACnet field length.");
        var bytes = _message.Span.Slice(_cursor, count);
        _cursor += count;
        return bytes;
    }

    internal BacnetReader(ReadOnlyMemory<byte> datagram)
    {
        if (datagram.Length < 8 || datagram.Length > BacnetWriter.MaxApdu + 6)
            throw PlcException.Frame("Invalid BACnet/IP datagram length.");
        _message = datagram;
        Expect(0x81);
        Expect(0x0A);
        if (ReadUInt16BigEndian(Field(2)) != datagram.Length)
            throw PlcException.Frame("BACnet BVLC length mismatch.");
        Expect(1);
        if ((Take() & 0xFC) != 0) throw PlcException.Frame("Expected a direct BACnet reply or notification.");
    }

    internal bool IsCov => Peek == 0x10 && _message.Span[7] == 2;

    // Do not let late replies complete another operation, even on transports that reuse a socket.
    internal bool Match(byte invoke, byte service)
    {
        byte pdu = Take();
        if (Take() != invoke) return false;
        if (pdu == 0x60 || pdu == 0x71)
        {
            byte reason = Take();
            End();
            throw new PlcException(new BacnetError(pdu == 0x60 ? BacnetFailure.Reject : BacnetFailure.Abort, reason));
        }
        if (pdu == 0x50)
        {
            Expect(service);
            var error = DeviceError();
            End();
            throw new PlcException(error);
        }
        if ((pdu & 0xF8) == 0x38) throw PlcException.Unsupported("BACnet segmentation is not enabled.");
        byte expected = service is BacnetWriter.Read or BacnetWriter.ReadMultiple ? (byte)0x30 : (byte)0x20;
        if (pdu != expected) throw PlcException.Frame("Unexpected BACnet APDU type.");
        Expect(service);
        return true;
    }

    static uint Number(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is < 1 or > 4) throw PlcException.Frame("Invalid BACnet integer size.");
        uint value = 0;
        foreach (byte b in bytes) value = (value << 8) | b;
        return value;
    }

    uint Unsigned(int context)
    {
        byte tag = Take();
        if ((tag & 0xF8) != (context << 4 | 8)) throw PlcException.Frame("BACnet context mismatch.");
        return Number(Field(tag & 7));
    }

    uint? Optional(int context) => Left > 0 && (Peek & 0xF8) == (context << 4 | 8) ? Unsigned(context) : null;

    static BacnetObjectId ObjectId(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 4) throw PlcException.Frame("Invalid BACnet object identifier length.");
        uint id = ReadUInt32BigEndian(bytes);
        return new((ushort)(id >> 22), id & 0x3FFFFF);
    }

    BacnetObjectId ObjectId(int context)
    {
        Expect((byte)(context << 4 | 12));
        return ObjectId(Field(4));
    }

    static BacnetBits Bits(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty || bytes[0] > 7 || bytes.Length == 1 && bytes[0] != 0 ||
            (bytes[^1] & ((1 << bytes[0]) - 1)) != 0)
            throw PlcException.Frame("Invalid BACnet bit-string padding.");
        return new(bytes[1..].ToArray(), (bytes.Length - 1) * 8 - bytes[0]);
    }

    static string Text(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) throw PlcException.Frame("Missing BACnet string encoding.");
        try
        {
            return data[0] switch
            {
                0 => new UTF8Encoding(false, true).GetString(data[1..]),
                5 => Encoding.Latin1.GetString(data[1..]),
                _ => throw PlcException.Unsupported("Unsupported BACnet character set.")
            };
        }
        catch (DecoderFallbackException) { throw PlcException.Conversion("Malformed BACnet text."); }
    }

    BacnetValue Application()
    {
        byte header = Take();
        if ((header & 8) != 0 || (header & 7) > 5)
            throw PlcException.Frame("Expected a primitive BACnet application tag.");
        int length = header & 7;
        var type = (BacnetType)(header >> 4);
        if (type == BacnetType.Boolean)
        {
            if (length > 1) throw PlcException.Frame("Invalid BACnet Boolean.");
            return new(type, length == 1);
        }
        if (length == 5)
        {
            length = Take();
            if (length == 254) length = ReadUInt16BigEndian(Field(2));
            else if (length == 255)
            {
                uint extended = ReadUInt32BigEndian(Field(4));
                if (extended > Left) throw PlcException.Frame("Oversized BACnet value.");
                length = (int)extended;
            }
        }
        var bytes = Field(length);
        object? value = type switch
        {
            BacnetType.Null when length == 0 => null,
            BacnetType.Unsigned or BacnetType.Enumerated => Number(bytes),
            BacnetType.Signed => (int)(Number(bytes) << (32 - 8 * length)) >> (32 - 8 * length),
            BacnetType.Real when length == 4 => ReadSingleBigEndian(bytes),
            BacnetType.Double when length == 8 => ReadDoubleBigEndian(bytes),
            BacnetType.OctetString => bytes.ToArray(),
            BacnetType.CharacterString => Text(bytes),
            BacnetType.BitString => Bits(bytes),
            BacnetType.ObjectIdentifier => ObjectId(bytes),
            _ when !Enum.IsDefined(type) => throw PlcException.Unsupported("Unsupported BACnet application tag."),
            _ => throw PlcException.Frame("Invalid BACnet application tag length.")
        };
        if (value is float f && !float.IsFinite(f) || value is double d && !double.IsFinite(d))
            throw PlcException.Conversion("Non-finite BACnet value.");
        return new(type, value);
    }

    PropertyResult Scalar(byte closing)
    {
        PropertyResult result;
        try { result = new(Application()); }
        catch (PlcException e) when (e.Error.Kind is PlcErrorKind.Unsupported or PlcErrorKind.Conversion)
        {
            result = new(null, e.Error);
        }
        Expect(closing);
        return result;
    }

    PlcError DeviceError()
    {
        uint ReadEnum()
        {
            byte tag = Take();
            if ((tag & 0xF8) != 0x90) throw PlcException.Frame("Invalid BACnet error enumeration.");
            return Number(Field(tag & 7));
        }
        uint group = ReadEnum(), code = ReadEnum();
        return new BacnetError(BacnetFailure.Error, code, group);
    }

    internal PropertyResult ReadProperty(BacnetProperty requested)
    {
        var actual = new BacnetProperty(ObjectId(0), Unsigned(1), Optional(2));
        if (actual != requested) throw PlcException.Frame("BACnet object, property or index mismatch.");
        Expect(0x3E);
        var result = Scalar(0x3F);
        End();
        return result;
    }

    internal Dictionary<BacnetProperty, PropertyResult> Multiple(IReadOnlyList<BacnetProperty> requested)
    {
        var missing = requested.ToHashSet();
        var values = new Dictionary<BacnetProperty, PropertyResult>();
        while (Left > 0)
        {
            var id = ObjectId(0);
            Expect(0x1E);
            if (Peek == 0x1F) throw PlcException.Frame("Empty BACnet result list.");
            while (Peek != 0x1F)
            {
                var key = new BacnetProperty(id, Unsigned(2), Optional(3));
                if (!missing.Remove(key)) throw PlcException.Frame("Unexpected or duplicate BACnet result.");
                byte opening = Take();
                if (opening == 0x4E) values.Add(key, Scalar(0x4F));
                else if (opening == 0x5E)
                {
                    values.Add(key, new(null, DeviceError()));
                    Expect(0x5F);
                }
                else throw PlcException.Frame("Malformed BACnet result.");
            }
            Expect(0x1F);
        }
        if (missing.Count > 0) throw PlcException.Frame("Incomplete BACnet property list.");
        return values;
    }

    internal BacnetCovNotification? Notification(uint processId, uint device, BacnetObjectId target, DateTimeOffset timestamp)
    {
        Expect(0x10);
        Expect(2);
        if (Unsigned(0) != processId || ObjectId(1) != new BacnetObjectId(8, device) || ObjectId(2) != target)
            return null;
        uint remaining = Unsigned(3);
        Expect(0x4E);
        var changes = new List<BacnetChange>();
        while (Peek != 0x4F)
        {
            if (changes.Count == 64) throw PlcException.Frame("Too many BACnet COV properties.");
            var property = new BacnetProperty(target, Unsigned(0), Optional(1));
            property.Validate();
            Expect(0x2E);
            var value = Application();
            Expect(0x2F);
            uint? priority = Optional(3);
            if (priority is 0 or > 16) throw PlcException.Frame("Invalid COV priority.");
            changes.Add(new(property, value, (byte?)priority));
        }
        Expect(0x4F);
        End();
        if (changes.Count == 0) throw PlcException.Frame("Empty BACnet COV notification.");
        return new(processId, device, target, remaining, changes, timestamp);
    }
}
