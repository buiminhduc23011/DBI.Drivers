using DBI.Drivers.Modbus.Exceptions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace DBI.Drivers.Modbus.Comm
{
    /// <summary>
    /// TCP adapter cho Modbus TCP. Hỗ trợ connect timeout, MBAP framed receive, và dispose đúng cách.
    /// </summary>
    public class ModbusEthernetAdapter : IDisposable
    {
        private TcpClient? tcpClient;
        private NetworkStream? stream;

        private readonly string ipAddress;
        private readonly int port;
        private readonly bool keepAlive;
        private readonly int connectTimeoutMs = DEFAULT_CONNECT_TIMEOUT_MS;
        private readonly int responseTimeoutMs = 2000;

        /// <summary>
        /// Leftover RX bytes after extracting one MBAP frame (sticky multi-PDU on one socket read).
        /// Consumed by the next <see cref="ReadMbapFrame"/> / <see cref="ReadExact"/> call.
        /// </summary>
        private readonly List<byte> _rxLeftover = new();

        private const int READ_BUFFER_SIZE = 2048;
        private const int DEFAULT_CONNECT_TIMEOUT_MS = 5000;

        /// <summary>
        /// Max MBAP Length field (UnitId + PDU). Standard Modbus ADU over TCP is ≤ 260 bytes total
        /// (6 header + ≤254 following); cap slightly above that, still within READ_BUFFER_SIZE.
        /// </summary>
        public const int MaxMbapLength = 260;

        public ModbusEthernetAdapter(string ipAddress, int port)
        {
            this.ipAddress = ipAddress ?? throw new ArgumentNullException(nameof(ipAddress));
            this.port = port;
        }

        public ModbusEthernetAdapter(string ipAddress, int port, ModbusConnectionOptions options) : this(ipAddress, port)
        {
            ArgumentNullException.ThrowIfNull(options);
            options.Validate();
            keepAlive = options.KeepAlive;
            connectTimeoutMs = options.ConnectTimeoutMs;
            responseTimeoutMs = options.ResponseTimeoutMs;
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

            _rxLeftover.Clear();
            tcpClient = new TcpClient();
            tcpClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, keepAlive);
            tcpClient.ReceiveTimeout = responseTimeoutMs;
            tcpClient.SendTimeout = responseTimeoutMs;

            using var cts = new CancellationTokenSource(connectTimeoutMs);
            try
            {
                var connectTask = tcpClient.ConnectAsync(ipAddress, port);
                if (!connectTask.Wait(connectTimeoutMs, cts.Token))
                {
                    tcpClient.Close();
                    tcpClient = null;
                    throw new TimeoutException($"Không thể kết nối tới {ipAddress}:{port} trong {connectTimeoutMs}ms");
                }
            }
            catch (OperationCanceledException)
            {
                tcpClient?.Close();
                tcpClient = null;
                throw new TimeoutException($"Không thể kết nối tới {ipAddress}:{port} trong {connectTimeoutMs}ms");
            }

            stream = tcpClient.GetStream();
        }

        /// <summary>
        /// Đóng kết nối và giải phóng tài nguyên. Xóa RX leftover để không mang frame dơ sang session sau.
        /// </summary>
        public void Close()
        {
            _rxLeftover.Clear();
            if (stream != null)
            {
                try { stream.Close(); } catch { /* ignore */ }
                stream = null;
            }
            if (tcpClient != null)
            {
                try { tcpClient.Close(); } catch { /* ignore */ }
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
        /// Legacy single-shot read (không theo MBAP Length). Không dùng cho Modbus TCP master PDUs.
        /// Prefer <see cref="ReadMbapFrame"/>.
        /// </summary>
        public byte[] Read()
        {
            if (stream == null)
                throw new InvalidOperationException("Chưa kết nối tới PLC");

            // Drain leftover first so sticky bytes are not stranded forever
            if (_rxLeftover.Count > 0)
            {
                var leftover = _rxLeftover.ToArray();
                _rxLeftover.Clear();
                return leftover;
            }

            byte[] buffer = new byte[READ_BUFFER_SIZE];
            int bytesRead = stream.Read(buffer, 0, buffer.Length);

            if (bytesRead == 0)
                return Array.Empty<byte>();

            byte[] result = new byte[bytesRead];
            Array.Copy(buffer, result, bytesRead);
            return result;
        }

        /// <summary>
        /// Read one complete Modbus TCP frame by MBAP Length:
        /// 1) ReadExact(6) → TransactionId, ProtocolId, Length
        /// 2) Validate ProtocolId == 0 and Length in [2, MaxMbapLength]
        /// 3) ReadExact(Length) → UnitId + PDU
        /// 4) Return full MBAP+PDU (6 + Length)
        ///
        /// Sticky multi-PDU: if the socket delivers multiple concatenated frames,
        /// only the first is returned; leftover bytes stay in the RX buffer for the next call.
        /// On timeout / IO / invalid framing the session is closed (IsConnected == false).
        /// </summary>
        public byte[] ReadMbapFrame()
        {
            try
            {
                if (stream == null)
                    throw new InvalidOperationException("Chưa kết nối tới PLC");

                byte[] header = ReadExact(6);
                ushort protocolId = (ushort)((header[2] << 8) | header[3]);
                ushort length = (ushort)((header[4] << 8) | header[5]);

                if (protocolId != 0)
                {
                    FailSession();
                    throw new ModbusInvalidResponseException(
                        $"Protocol ID không hợp lệ ({protocolId}), expected 0");
                }

                // Length covers UnitId + Function + data; minimum 2 bytes for a valid PDU shell
                if (length < 2 || length > MaxMbapLength)
                {
                    FailSession();
                    throw new ModbusInvalidResponseException(
                        $"MBAP Length không hợp lệ ({length}), expected 2..{MaxMbapLength}");
                }

                byte[] body = ReadExact(length);
                byte[] frame = new byte[6 + length];
                Buffer.BlockCopy(header, 0, frame, 0, 6);
                Buffer.BlockCopy(body, 0, frame, 6, length);
                return frame;
            }
            catch (ModbusInvalidResponseException)
            {
                FailSession();
                throw;
            }
            catch (ModbusNoResponseException)
            {
                FailSession();
                throw;
            }
            catch (IOException)
            {
                FailSession();
                throw;
            }
            catch (SocketException)
            {
                FailSession();
                throw;
            }
            catch (TimeoutException)
            {
                FailSession();
                throw;
            }
            catch (ObjectDisposedException)
            {
                FailSession();
                throw;
            }
        }

        /// <summary>
        /// Force-close the session (timeout / invalid frame / poison stream).
        /// After this, <see cref="IsConnected"/> is false.
        /// </summary>
        public void FailSession() => Close();

        /// <summary>
        /// Đọc chính xác n byte (ưu tiên leftover RX, sau đó đợi đủ từ socket).
        /// </summary>
        public byte[] ReadExact(int length)
        {
            if (length < 0)
                throw new ArgumentOutOfRangeException(nameof(length));
            if (stream == null)
                throw new InvalidOperationException("Chưa kết nối tới PLC");

            byte[] buffer = new byte[length];
            int totalRead = 0;

            // Consume sticky leftover first
            if (_rxLeftover.Count > 0)
            {
                int fromLeftover = Math.Min(_rxLeftover.Count, length);
                _rxLeftover.CopyTo(0, buffer, 0, fromLeftover);
                _rxLeftover.RemoveRange(0, fromLeftover);
                totalRead = fromLeftover;
            }

            while (totalRead < length)
            {
                int read;
                try
                {
                    read = stream.Read(buffer, totalRead, length - totalRead);
                }
                catch (IOException)
                {
                    FailSession();
                    throw;
                }
                catch (SocketException)
                {
                    FailSession();
                    throw;
                }
                catch (ObjectDisposedException)
                {
                    FailSession();
                    throw;
                }

                if (read <= 0)
                {
                    FailSession();
                    throw new ModbusNoResponseException("Mất kết nối tới PLC (EOF mid-frame)");
                }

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
                    bool hasData = socket.Available > 0 || _rxLeftover.Count > 0;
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
