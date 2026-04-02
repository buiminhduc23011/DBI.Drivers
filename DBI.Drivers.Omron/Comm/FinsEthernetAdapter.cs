using System.Net;
using System.Net.Sockets;

namespace DBI.Drivers.Omron.Comm;

/// <summary>
/// TCP transport adapter for FINS protocol.
/// Manages TcpClient lifecycle, connection timeout, and reliable state detection.
/// Mirrors ModbusEthernetAdapter from DBI.Drivers.Modbus.
/// </summary>
public class FinsEthernetAdapter : IFinsTransport
{
    private const int DEFAULT_CONNECT_TIMEOUT_MS = 5000;
    private const int DEFAULT_READ_BUFFER_SIZE = 2048;
    private const int FINS_DEFAULT_PORT = 9600;

    private readonly string _ipAddress;
    private readonly int _port;

    private TcpClient? _tcpClient;
    private NetworkStream? _stream;
    private bool _disposed;

    public FinsEthernetAdapter(string ipAddress, int port = FINS_DEFAULT_PORT)
    {
        _ipAddress = ipAddress ?? throw new ArgumentNullException(nameof(ipAddress));
        _port = port;
    }

    public bool IsConnected
    {
        get
        {
            if (_tcpClient == null) return false;
            try
            {
                var socket = _tcpClient.Client;
                if (socket == null) return false;
                // Poll + Available for accurate detection (Connected can be stale)
                bool readable = socket.Poll(0, SelectMode.SelectRead);
                int available = socket.Available;
                // If readable but no data available, peer has closed connection
                if (readable && available == 0) return false;
                return _tcpClient.Connected;
            }
            catch
            {
                return false;
            }
        }
    }

    public void Connect()
    {
        if (_tcpClient != null && !_tcpClient.Connected)
            Close();

        _tcpClient = new TcpClient();
        _tcpClient.ReceiveTimeout = 2000;
        _tcpClient.SendTimeout = 2000;

        using var cts = new CancellationTokenSource(DEFAULT_CONNECT_TIMEOUT_MS);
        try
        {
            _tcpClient.ConnectAsync(IPAddress.Parse(_ipAddress), _port)
                .Wait(DEFAULT_CONNECT_TIMEOUT_MS, cts.Token);
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"Connection to {_ipAddress}:{_port} timed out after {DEFAULT_CONNECT_TIMEOUT_MS}ms");
        }

        _stream = _tcpClient.GetStream();
    }

    public void Close()
    {
        _stream?.Dispose();
        _stream = null;
        _tcpClient?.Dispose();
        _tcpClient = null;
    }

    public void Write(byte[] data, int offset, int size)
    {
        if (_stream == null)
            throw new InvalidOperationException("Not connected. Call Connect() first.");

        _stream.Write(data, offset, size);
        _stream.Flush();
    }

    public byte[] Read()
    {
        if (_stream == null)
            throw new InvalidOperationException("Not connected. Call Connect() first.");

        byte[] headerBytes = ReadExact(16);
        var header = TCP.FinsTcpHeader.FromBytes(headerBytes);

        if (header.Length < 8)
            throw new IOException($"Invalid FINS/TCP frame length: {header.Length}");

        int payloadLength = checked((int)header.Length - 8);
        byte[] payload = payloadLength == 0
            ? Array.Empty<byte>()
            : ReadExact(payloadLength);

        byte[] result = new byte[headerBytes.Length + payload.Length];
        Array.Copy(headerBytes, result, headerBytes.Length);
        if (payload.Length > 0)
            Array.Copy(payload, 0, result, headerBytes.Length, payload.Length);

        return result;
    }

    public byte[] ReadExact(int length)
    {
        if (_stream == null)
            throw new InvalidOperationException("Not connected. Call Connect() first.");

        byte[] buffer = new byte[length];
        int totalRead = 0;

        while (totalRead < length)
        {
            int bytesRead = _stream.Read(buffer, totalRead, length - totalRead);
            if (bytesRead == 0)
                throw new IOException("Connection closed by remote host.");
            totalRead += bytesRead;
        }

        return buffer;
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
            Close();
        }
        _disposed = true;
    }
}
