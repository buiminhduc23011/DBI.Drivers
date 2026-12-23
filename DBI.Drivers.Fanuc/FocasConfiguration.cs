using System.Net;
using System.Net.Sockets;
using DBI.Drivers.Core;

namespace DBI.Drivers.Fanuc;

public enum FocasModel { Series0iD = 4, Series0iF = 6 }
public enum FocasMachine { Machining, Turning }
public enum FocasFunction { SystemInfo, Status, ActualFeed, ActualSpindle }

/// <summary>Read-only FOCAS Ethernet configuration. The SDK timeout is a positive whole number of seconds.</summary>
public sealed record FocasConfiguration(string Host, int Port, FocasModel Model, FocasMachine Machine) : PlcSessionOptions
{
    public int NativeTimeoutSeconds { get; init; } = 4;

    public override void Validate()
    {
        base.Validate();
        if (!Enum.IsDefined(Model) || !Enum.IsDefined(Machine))
            throw new ArgumentException("Select a supported FOCAS controller and single-path machine.");
        if (string.IsNullOrWhiteSpace(Host) || Host.Length > 253 ||
            !Host.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.') ||
            Uri.CheckHostName(Host) is not (UriHostNameType.Dns or UriHostNameType.IPv4) ||
            IPAddress.TryParse(Host, out var ip) && (ip.AddressFamily != AddressFamily.InterNetwork || ip.ToString() != Host))
            throw new ArgumentException("Specify an ASCII host name or canonical IPv4 address.", nameof(Host));
        if (Port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(Port));
        if (NativeTimeoutSeconds is < 1 or > 120) throw new ArgumentOutOfRangeException(nameof(NativeTimeoutSeconds));
    }
}

public sealed record FocasSystemInfo(FocasModel Model, FocasMachine Machine, string Series, string Version,
    int Axes, int MaxAxes);

/// <summary>Status is signed as in the vendor API. NativeCode preserves the raw 16 bits.</summary>
public sealed record FocasError : PlcError
{
    public short Status { get; }
    public string Function { get; }

    internal FocasError(string function, short status) : base(status switch
    {
        -17 => PlcErrorKind.Frame,
        -16 or -8 => PlcErrorKind.Transport,
        -15 or -7 or -3 => PlcErrorKind.Configuration,
        -6 => PlcErrorKind.Transport,
        _ => PlcErrorKind.Device
    }, $"FOCAS {function} returned {status}.", unchecked((ushort)status))
    {
        Status = status;
        Function = function;
    }
}

/// <summary>Per-session SDK instance. Created and disposed on the thread owning the handle.
/// An implementation fills the Windows ABI record for the requested function only on success.</summary>
public interface IFocasSdk : IDisposable
{
    short Allocate(string host, ushort port, int timeoutSeconds, out ushort handle);
    short Read(ushort handle, FocasFunction function, Span<byte> record);
    short Free(ushort handle);
}
