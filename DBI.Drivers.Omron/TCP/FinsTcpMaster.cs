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
    private readonly object _transaction = new();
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
        lock (_transaction) ConnectCore();
    }

    private void ConnectCore()
    {
        // Step 1: TCP connect
        _adapter.Connect();

        try
        {
            // Step 2: FINS node address negotiation
            byte[] nodeRequest = FinsMessage.BuildNodeAddressRequest(0);
            byte[] nodeResponse = _adapter.Exchange(nodeRequest, negotiate: true);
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
        lock (_transaction)
        {
            byte[] frame = FinsMessage.BuildMemoryAreaRead(
                ServerNode, ClientNode, areaCode, address, bitOffset, count);
            return Transact(frame, areaCode, count);
        }
    }

    /// <summary>
    /// Write data to a PLC memory area (FINS command 0x0102).
    /// </summary>
    public void MemoryAreaWrite(byte areaCode, ushort address, byte bitOffset, ushort count, byte[] data)
    {
        lock (_transaction)
        {
            byte[] frame = FinsMessage.BuildMemoryAreaWrite(
                ServerNode, ClientNode, areaCode, address, bitOffset, count, data);
            Transact(frame, areaCode, 0);
        }
    }

    private byte[] Transact(byte[] frame, byte areaCode, int readCount)
    {
        try
        {
            byte[] response = _adapter.Exchange(frame);
            FinsMessage.ValidateResponseEcho(frame, response);
            for (int i = 0; i < 3; i++)
                if (response[19 + i] != frame[22 + i] || response[22 + i] != frame[19 + i])
                    throw new FinsException("FINS response route mismatch.");

            var (mainCode, subCode) = FinsMessage.ParseEndCode(response);
            if (mainCode != 0 || subCode != 0)
                throw new FinsEndCodeException(mainCode, subCode);

            byte[] data = FinsMessage.ExtractReadData(response);
            // Validate supported CS/CJ codes only. Custom raw areas may have other element widths.
            int width = areaCode switch
            {
                0x02 or 0x09 or >= 0x20 and <= 0x2c or >= 0x30 and <= 0x33 => 1,
                0x82 or 0x89 or >= 0xa0 and <= 0xac or >= 0xb0 and <= 0xb3 => 2,
                _ => 0
            };
            if ((readCount == 0 || width != 0) && data.Length != width * readCount)
                throw new FinsException("Unexpected FINS memory data length.");
            if (width == 1)
                foreach (byte value in data)
                    if (value > 1) throw new FinsException("Invalid FINS bit value.");
            return data;
        }
        catch (FinsEndCodeException) { throw; } // A correlated PLC error left the stream aligned.
        catch
        {
            _adapter.Close();
            throw;
        }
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
