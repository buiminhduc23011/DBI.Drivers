namespace DBI.Drivers.Omron.Comm;

/// <summary>
/// Unified FINS master interface for memory area read/write operations.
/// Mirrors IUnifiedModbusMaster from DBI.Drivers.Modbus.
/// </summary>
public interface IFinsMaster : IDisposable
{
    /// <summary>Connect to PLC and perform FINS node address negotiation.</summary>
    void Connect();

    /// <summary>Disconnect from PLC.</summary>
    void Disconnect();

    /// <summary>Current connection state.</summary>
    bool IsConnected { get; }

    /// <summary>PLC's FINS node address (assigned during handshake).</summary>
    byte ServerNode { get; }

    /// <summary>Client's FINS node address (assigned during handshake).</summary>
    byte ClientNode { get; }

    /// <summary>
    /// Read data from a PLC memory area (FINS command 0x0101).
    /// </summary>
    /// <param name="areaCode">FINS memory area code (e.g., 0x82 for DM Word).</param>
    /// <param name="address">Start address within the memory area.</param>
    /// <param name="bitOffset">Bit offset (0x00 for word access).</param>
    /// <param name="count">Number of words/bits to read.</param>
    /// <returns>Raw response data bytes.</returns>
    byte[] MemoryAreaRead(byte areaCode, ushort address, byte bitOffset, ushort count);

    /// <summary>
    /// Write data to a PLC memory area (FINS command 0x0102).
    /// </summary>
    /// <param name="areaCode">FINS memory area code (e.g., 0x82 for DM Word).</param>
    /// <param name="address">Start address within the memory area.</param>
    /// <param name="bitOffset">Bit offset (0x00 for word access).</param>
    /// <param name="count">Number of words/bits to write.</param>
    /// <param name="data">Data bytes to write.</param>
    void MemoryAreaWrite(byte areaCode, ushort address, byte bitOffset, ushort count, byte[] data);
}
