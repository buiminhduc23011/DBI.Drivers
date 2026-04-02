namespace DBI.Drivers.Omron;

/// <summary>
/// Omron PLC connection types.
/// Mirrors DeltaConnectionType from DBI.Drivers.Delta.PLC.
/// </summary>
public enum OmronConnectionType
{
    /// <summary>FINS over TCP/IP (default port 9600). Most common for modern PLCs.</summary>
    FinsTcp,

    /// <summary>FINS over UDP/IP (default port 9600). Lower overhead, no connection state.</summary>
    FinsUdp,

    /// <summary>Host Link (serial ASCII protocol). Used for older PLCs or point-to-point connections.</summary>
    Hostlink
}
