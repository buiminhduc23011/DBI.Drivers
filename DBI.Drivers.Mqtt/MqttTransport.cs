using System.Buffers;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using DBI.Drivers.Core;
using MQTTnet;
using MQTTnet.Adapter;
using MQTTnet.Channel;
using MQTTnet.Diagnostics.Logger;
using MQTTnet.Exceptions;
using MQTTnet.Formatter;
using MQTTnet.Implementations;
using MQTTnet.Packets;

namespace DBI.Drivers.Mqtt;

/// <summary>Inspect the fixed header before MQTTnet allocates the body. TLS remains owned by MQTTnet.</summary>
internal sealed class LimitedChannel(MqttClientOptions options, int limit, Action<PlcError> fault) : IMqttChannel
{
    readonly MqttTcpChannel _tcp = new(options);
    int _lengthBytes = -1;
    int _length, _remaining;

    public X509Certificate2 ClientCertificate => _tcp.ClientCertificate;
    public EndPoint LocalEndPoint => _tcp.LocalEndPoint;
    public EndPoint RemoteEndPoint => _tcp.RemoteEndPoint;
    public bool IsSecureConnection => _tcp.IsSecureConnection;
    public Task ConnectAsync(CancellationToken cancellationToken) => _tcp.ConnectAsync(cancellationToken);
    public Task DisconnectAsync(CancellationToken cancellationToken) => _tcp.DisconnectAsync(cancellationToken);
    public void Dispose() => _tcp.Dispose();

    public Task WriteAsync(ReadOnlySequence<byte> buffer, bool isEndOfPacket, CancellationToken cancellationToken) =>
        _tcp.WriteAsync(buffer, isEndOfPacket, cancellationToken);

    public async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        int size = await _tcp.ReadAsync(buffer, offset, count, cancellationToken).ConfigureAwait(false);
        for (int i = offset; i < offset + size; i++)
        {
            if (_remaining != 0)
            {
                int skip = Math.Min(_remaining, offset + size - i);
                _remaining -= skip;
                i += skip - 1;
                continue;
            }
            if (_lengthBytes < 0)
            {
                _lengthBytes = 0;
                _length = 0;
                continue;
            }
            byte digit = buffer[i];
            _length |= (digit & 127) << (7 * _lengthBytes++);
            bool last = (digit & 128) == 0;
            if (!last && _lengthBytes == 4 || last && digit == 0 && _lengthBytes > 1)
                Reject(PlcErrorKind.Frame, "Invalid MQTT remaining length.");
            if (_length + _lengthBytes + 1 > limit)
                Reject(PlcErrorKind.Capacity, "MQTT inbound packet exceeds configured maximum.");
            if (!last) continue;
            _remaining = _length;
            _lengthBytes = -1;
        }
        return size;
    }

    void Reject(PlcErrorKind kind, string message)
    {
        fault(new(kind, message));
        throw new MqttProtocolViolationException(message);
    }
}

internal sealed class MqttTransport(MqttConfiguration config, Action<PlcError> fault,
    Action<MqttPacket> received, Action<MqttPacket> sending) : IMqttClientAdapterFactory
{
    public IMqttChannelAdapter CreateClientAdapter(MqttClientOptions options, MqttPacketInspector inspector, IMqttNetLogger logger)
    {
        var channel = new LimitedChannel(options, config.MaxPacketBytes, fault);
        var formatter = new MqttPacketFormatterAdapter(options.ProtocolVersion,
            new MqttBufferWriter(options.WriterBufferSize, options.WriterBufferSizeMax));
        return new InboundAdapter(new MqttChannelAdapter(channel, formatter, logger)
        {
            PacketInspector = inspector,
            AllowPacketFragmentation = options.AllowPacketFragmentation
        }, received, sending);
    }

    // PUBLISH and PUBREL must be observed in wire order, ahead of MQTTnet's asynchronous delivery queue.
    sealed class InboundAdapter(MqttChannelAdapter inner, Action<MqttPacket> inspect, Action<MqttPacket> send) : IMqttChannelAdapter
    {
        public long BytesReceived => inner.BytesReceived;
        public long BytesSent => inner.BytesSent;
        public X509Certificate2 ClientCertificate => inner.ClientCertificate;
        public EndPoint LocalEndPoint => inner.LocalEndPoint;
        public EndPoint RemoteEndPoint => inner.RemoteEndPoint;
        public bool IsSecureConnection => inner.IsSecureConnection;
        public MqttPacketFormatterAdapter PacketFormatterAdapter => inner.PacketFormatterAdapter;
        public Task ConnectAsync(CancellationToken cancellationToken) => inner.ConnectAsync(cancellationToken);
        public Task DisconnectAsync(CancellationToken cancellationToken) => inner.DisconnectAsync(cancellationToken);
        public Task SendPacketAsync(MqttPacket packet, CancellationToken cancellationToken)
        {
            send(packet);
            return inner.SendPacketAsync(packet, cancellationToken);
        }
        public void ResetStatistics() => inner.ResetStatistics();
        public void Dispose() => inner.Dispose();

        public async Task<MqttPacket> ReceivePacketAsync(CancellationToken cancellationToken)
        {
            var packet = await inner.ReceivePacketAsync(cancellationToken).ConfigureAwait(false);
            if (packet != null) inspect(packet);
            return packet!;
        }
    }
}
