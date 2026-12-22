using DBI.Drivers.Core;

namespace DBI.Drivers.McProtocol;

public sealed record McRoute(byte Network = 0, byte Pc = 0xFF, ushort ModuleIo = 0x03FF, byte Station = 0)
{
    internal void Validate()
    {
        if (Network > 239 || (Network == 0 ? Pc != 0xff : Pc is not (>= 1 and <= 120 or 0x7d or 0x7e)))
            throw new ArgumentException("Invalid MC network/station combination.");
        if (ModuleIo > 0x3ff || Station > 31) throw new ArgumentException("Invalid module I/O or multidrop station.");
    }
}

public sealed record McLimits(int Words = 960, int Bits = 3584, int RandomPoints = 192)
{
    internal void Validate()
    {
        if (Words is < 1 or > 960 || Bits is < 1 or > 7168 || RandomPoints is < 0 or > 192)
            throw new ArgumentOutOfRangeException(nameof(McLimits));
    }
}

public enum McFrame { Binary3E, Binary1E, Binary4E, Ascii3EOctal }
public enum McTransport { Tcp, Udp }

public sealed record McOptions(PlcConnectionOptions Connection)
{
    public McFrame Frame { get; init; }
    public McTransport Transport { get; init; }
    public McRoute Route { get; init; } = new();
    public McLimits Limits { get; init; } = new();
    /// <summary>250 ms units. FX5U built-in Ethernet requires 0. The client deadline is independent.</summary>
    public ushort MonitoringTimer { get; init; }
}

public readonly record struct McDevice(byte Code, int Number)
{
    internal void Check(int count)
    {
        if (Number < 0 || Number + (long)count > 0x1000000) throw PlcException.Address("Outside 24-bit device range.");
    }
}

public sealed record McRandomResult(ushort[] Words, uint[] DoubleWords);
