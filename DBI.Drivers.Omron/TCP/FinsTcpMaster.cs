using DBI.Drivers.Omron.Comm;
using DBI.Drivers.Omron.Exceptions;

namespace DBI.Drivers.Omron.TCP;

/// <summary>
/// FINS over TCP master implementation.
/// Handles node address negotiation and FINS command execution.
/// Mirrors ModbusTCPMaster from DBI.Drivers.Modbus.
/// </summary>
public class FinsTcpMaster : IFinsMaster
{
    private readonly FinsEthernetAdapter _adapter;
    private bool _disposed;

    public byte ServerNode { get; private set; }
    public byte ClientNode { get; private set; }
    public bool IsConnected => _adapter.IsConnected;

    /// <summary>
    /// Create a new FINS/TCP master.
    /// </summary>
    /// <param name="ipAddress">PLC IP address.</param>
    /// <param name="port">FINS/TCP port (default 9600).</param>
    public FinsTcpMaster(string ipAddress, int port = 9600)
    {
        _adapter = new FinsEthernetAdapter(ipAddress, port);
    }

    /// <summary>
    /// Connect to PLC and perform FINS node address negotiation.
    /// </summary>
    public void Connect()
    {
        // Step 1: TCP connect
        _adapter.Connect();

        try
        {
            // Step 2: FINS node address negotiation
            byte[] nodeRequest = FinsMessage.BuildNodeAddressRequest(0);
            _adapter.Write(nodeRequest, 0, nodeRequest.Length);

            byte[] nodeResponse = _adapter.ReadExact(24);
            var (serverNode, clientNode) = FinsMessage.ParseNodeAddressResponse(nodeResponse);

            ServerNode = serverNode;
            ClientNode = clientNode;
        }
        catch
        {
            // Don't leave a half-connected socket behind on negotiation failure.
            _adapter.Close();
            throw;
        }
    }

    public void Disconnect()
    {
        _adapter.Close();
    }

    /// <summary>
    /// Read data from a PLC memory area (FINS command 0x0101).
    /// </summary>
    public byte[] MemoryAreaRead(byte areaCode, ushort address, byte bitOffset, ushort count)
    {
        byte[] frame = FinsMessage.BuildMemoryAreaRead(
            ServerNode, ClientNode, areaCode, address, bitOffset, count);

        _adapter.Write(frame, 0, frame.Length);

        byte[] response = _adapter.Read();
        FinsMessage.ValidateResponseEcho(frame, response);

        // Validate end code
        var (mainCode, subCode) = FinsMessage.ParseEndCode(response);
        if (mainCode != 0x00 || subCode != 0x00)
            throw new FinsEndCodeException(mainCode, subCode);

        return FinsMessage.ExtractReadData(response);
    }

    /// <summary>
    /// Write data to a PLC memory area (FINS command 0x0102).
    /// </summary>
    public void MemoryAreaWrite(byte areaCode, ushort address, byte bitOffset, ushort count, byte[] data)
    {
        byte[] frame = FinsMessage.BuildMemoryAreaWrite(
            ServerNode, ClientNode, areaCode, address, bitOffset, count, data);

        _adapter.Write(frame, 0, frame.Length);

        byte[] response = _adapter.Read();
        FinsMessage.ValidateResponseEcho(frame, response);

        // Validate end code
        var (mainCode, subCode) = FinsMessage.ParseEndCode(response);
        if (mainCode != 0x00 || subCode != 0x00)
            throw new FinsEndCodeException(mainCode, subCode);
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_disposed) return;
        if (disposing)
        {
            _adapter.Dispose();
        }
        _disposed = true;
    }
}
