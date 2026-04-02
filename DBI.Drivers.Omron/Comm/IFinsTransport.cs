namespace DBI.Drivers.Omron.Comm;

/// <summary>
/// Abstraction for FINS transport layer (TCP, UDP, Serial).
/// Mirrors IModbusTransport from DBI.Drivers.Modbus.
/// </summary>
public interface IFinsTransport : IDisposable
{
    /// <summary>Establish connection to PLC.</summary>
    void Connect();

    /// <summary>Close connection and release resources.</summary>
    void Close();

    /// <summary>Send raw bytes to PLC.</summary>
    void Write(byte[] data, int offset, int size);

    /// <summary>Read response bytes from PLC (variable length).</summary>
    byte[] Read();

    /// <summary>Read exact number of bytes from PLC.</summary>
    byte[] ReadExact(int length);

    /// <summary>Current connection state.</summary>
    bool IsConnected { get; }
}
