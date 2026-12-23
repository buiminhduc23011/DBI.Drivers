using System.Net;
using System.Net.Sockets;
using DBI.Drivers.Core;

namespace DBI.Drivers.Bacnet;

/// <summary>A direct, unrouted BACnet/IP peer. DeviceInstance identifies the originator of COV reports.</summary>
public sealed record BacnetIpOptions(PlcConnectionOptions Connection, uint DeviceInstance)
{
    public bool UseReadPropertyMultiple { get; init; } = true;
    public int MaxPropertiesPerRequest { get; init; } = 16;
    public int MaxSubscriptions { get; init; } = 16;
    public byte InitialInvokeId { get; init; }

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(Connection);
        Connection.Validate();
        if (!IPAddress.TryParse(Connection.Host, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork ||
            ip.ToString() != Connection.Host || ip.GetAddressBytes()[0] is 0 or >= 224 || ip.GetAddressBytes()[3] is 0 or 255)
            throw new ArgumentException("A direct unicast IPv4 address is required.", nameof(Connection));
        if (DeviceInstance >= 0x3FFFFF || MaxPropertiesPerRequest is < 1 or > 32 || MaxSubscriptions is < 1 or > 64)
            throw new ArgumentException("Invalid device instance or BACnet capacity.");
    }
}

public readonly record struct BacnetObjectId(ushort Type, uint Instance)
{
    internal uint Packed => Type <= 1023 && Instance < 0x3FFFFF
        ? ((uint)Type << 22) | Instance : throw PlcException.Address("Invalid or wildcard BACnet object.");
}

public readonly record struct BacnetProperty(BacnetObjectId Object, uint Identifier, uint? ArrayIndex = null)
{
    public const uint PresentValue = 85, ObjectName = 77, StatusFlags = 111, Units = 117, PriorityArray = 87;

    internal void Validate()
    {
        _ = Object.Packed;
        if (Identifier is > 0x3FFFFF or 8 or 80 or 105)
            throw PlcException.Address("Specify one BACnet property, not a property set.");
    }
}

public sealed record BacnetTag(string Id, BacnetProperty Property)
{
    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id) || Id.Length > 256) throw PlcException.Address("Invalid BACnet tag ID.");
        Property.Validate();
    }
}

public enum BacnetType : byte
{
    Null = 0, Boolean = 1, Unsigned = 2, Signed = 3, Real = 4, Double = 5, OctetString = 6,
    CharacterString = 7, BitString = 8, Enumerated = 9, ObjectIdentifier = 12
}

/// <summary>Bit 0 is the most significant bit of Data[0]. Trailing unused bits must be zero.</summary>
public sealed record BacnetBits(byte[] Data, int BitCount)
{
    public bool IsSet(int index) => index >= 0 && index < BitCount
        ? (Data[index / 8] & (0x80 >> (index % 8))) != 0 : throw new ArgumentOutOfRangeException(nameof(index));
}

public sealed record BacnetValue(BacnetType Type, object? Data)
{
    public static BacnetValue Null { get; } = new(BacnetType.Null, null);
    public T Get<T>() => Data is T value ? value : throw PlcException.Conversion("BACnet application type mismatch.");
}

public sealed record BacnetBatchResult(IReadOnlyList<PlcReadResult<BacnetValue>> Results)
{
    public bool IsGood => Results.All(r => r.IsGood);
}

public enum BacnetFailure { Error, Reject, Abort }

public sealed record BacnetError(BacnetFailure Failure, uint Code, uint? ErrorClass = null) :
    PlcError(PlcErrorKind.Device, Failure == BacnetFailure.Error
        ? $"BACnet error class {ErrorClass}, code {Code}." : $"BACnet {Failure} {Code}.", Code);

public sealed record BacnetChange(BacnetProperty Property, BacnetValue Value, byte? Priority);
public sealed record BacnetCovNotification(uint ProcessId, uint DeviceInstance, BacnetObjectId Object,
    uint SecondsRemaining, IReadOnlyList<BacnetChange> Changes, DateTimeOffset TimestampUtc);
