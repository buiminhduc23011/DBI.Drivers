using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace DBI.Drivers.Modbus.Comm
{
    /// <summary>
    /// TCP adapter cho Modbus TCP. Hỗ trợ connect timeout và dispose đúng cách.
    /// </summary>
    public class ModbusEthernetAdapter : IDisposable
    {
        private TcpClient? tcpClient;
        private NetworkStream? stream;

        private readonly string ipAddress;
        private readonly int port;

        private const int READ_BUFFER_SIZE = 2048;
        private const int DEFAULT_CONNECT_TIMEOUT_MS = 5000;

        public ModbusEthernetAdapter(string ipAddress, int port)
        {
            this.ipAddress = ipAddress ?? throw new ArgumentNullException(nameof(ipAddress));
            this.port = port;
        }

        /// <summary>
        /// Kết nối tới PLC qua Modbus TCP với timeout 5 giây.
        /// Dispose TcpClient cũ trước khi tạo mới để tránh socket zombie.
        /// </summary>
        public void Connect()
        {
            if (tcpClient != null && !tcpClient.Connected)
                Close();

            if (tcpClient != null && tcpClient.Connected) return;

            tcpClient = new TcpClient();
            tcpClient.ReceiveTimeout = 2000;
            tcpClient.SendTimeout = 2000;

            using var cts = new CancellationTokenSource(DEFAULT_CONNECT_TIMEOUT_MS);
            try
            {
                var connectTask = tcpClient.ConnectAsync(IPAddress.Parse(ipAddress), port);
                if (!connectTask.Wait(DEFAULT_CONNECT_TIMEOUT_MS, cts.Token))
                {
                    tcpClient.Close();
                    tcpClient = null;
                    throw new TimeoutException($"Không thể kết nối tới {ipAddress}:{port} trong {DEFAULT_CONNECT_TIMEOUT_MS}ms");
                }
            }
            catch (OperationCanceledException)
            {
                tcpClient?.Close();
                tcpClient = null;
                throw new TimeoutException($"Không thể kết nối tới {ipAddress}:{port} trong {DEFAULT_CONNECT_TIMEOUT_MS}ms");
            }

            stream = tcpClient.GetStream();
        }

        /// <summary>
        /// Đóng kết nối và giải phóng tài nguyên.
        /// </summary>
        public void Close()
        {
            if (stream != null)
            {
                stream.Close();
                stream = null;
            }
            if (tcpClient != null)
            {
                tcpClient.Close();
                tcpClient = null;
            }
        }

        /// <summary>
        /// Gửi dữ liệu raw bytes (Modbus TCP frame).
        /// </summary>
        public void Write(byte[] data, int offset, int size)
        {
            if (stream == null)
                throw new InvalidOperationException("Chưa kết nối tới PLC");

            stream.Write(data, offset, size);
        }

        /// <summary>
        /// Đọc dữ liệu trả về từ PLC (blocking read).
        /// </summary>
        public byte[] Read()
        {
            if (stream == null)
                throw new InvalidOperationException("Chưa kết nối tới PLC");

            byte[] buffer = new byte[READ_BUFFER_SIZE];
            int bytesRead = stream.Read(buffer, 0, buffer.Length);

            if (bytesRead == 0)
                return Array.Empty<byte>();

            byte[] result = new byte[bytesRead];
            Array.Copy(buffer, result, bytesRead);
            return result;
        }

        /// <summary>
        /// Đọc chính xác n byte (đợi đủ số byte cần đọc).
        /// </summary>
        public byte[] ReadExact(int length)
        {
            if (stream == null)
                throw new InvalidOperationException("Chưa kết nối tới PLC");

            byte[] buffer = new byte[length];
            int totalRead = 0;

            while (totalRead < length)
            {
                int read = stream.Read(buffer, totalRead, length - totalRead);
                if (read <= 0)
                    throw new Exception("Mất kết nối tới PLC");
                totalRead += read;
            }
            return buffer;
        }

        /// <summary>
        /// Kiểm tra trạng thái kết nối bằng cách poll socket thực sự.
        /// tcpClient.Connected chỉ reflect lần I/O cuối — kết hợp với poll để chính xác hơn.
        /// </summary>
        public bool IsConnected
        {
            get
            {
                if (tcpClient == null || !tcpClient.Connected) return false;
                try
                {
                    // Poll: kiểm tra xem socket có readable (nghĩa là connection bị drop) không
                    // Poll(0, SelectMode.SelectRead) = true khi có data hoặc connection đóng
                    var socket = tcpClient.Client;
                    if (socket == null || !socket.Connected) return false;
                    bool readable = socket.Poll(0, SelectMode.SelectRead);
                    bool hasData = socket.Available > 0;
                    // Nếu readable nhưng không có data → peer đã đóng connection
                    if (readable && !hasData) return false;
                    return true;
                }
                catch
                {
                    return false;
                }
            }
        }

        public void Dispose()
        {
            Close();
        }
    }
}
