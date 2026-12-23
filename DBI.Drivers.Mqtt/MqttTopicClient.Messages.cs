using System.Buffers;
using DBI.Drivers.Core;
using MQTTnet;
using MQTTnet.Exceptions;
using MQTTnet.Packets;
using MQTTnet.Protocol;

namespace DBI.Drivers.Mqtt;

public sealed partial class MqttTopicClient
{
    // The gate allows only one application operation at a time. Keep the opposite direction's
    // acknowledgements independent, even when the broker uses the same packet identifier.
    void Sending(Connection connection, MqttPacket packet)
    {
        lock (_sync)
        {
            if (connection != _current) return;
            switch (packet)
            {
                case MqttSubscribePacket subscribe:
                    connection.PacketId = subscribe.PacketIdentifier;
                    connection.Expected = typeof(MqttSubAckPacket);
                    break;
                case MqttPublishPacket publish:
                    connection.PacketId = publish.PacketIdentifier;
                    connection.RejectedPubRec = null;
                    connection.FailedPubComp = null;
                    connection.Expected = publish.QualityOfServiceLevel switch
                    {
                        MqttQualityOfServiceLevel.AtLeastOnce => typeof(MqttPubAckPacket),
                        MqttQualityOfServiceLevel.ExactlyOnce => typeof(MqttPubRecPacket),
                        _ => null
                    };
                    break;
                case MqttPubRelPacket release:
                    // MQTTnet 5.2 requests PUBREL even after a negative PUBREC. The exchange already
                    // ended with that reason code (MQTT 5 §4.3.3). Do not send another packet.
                    if (connection.RejectedPubRec is byte code)
                        throw PlcException.Device(code, "Broker rejected MQTT QoS 2 publication.");
                    connection.PacketId = release.PacketIdentifier;
                    connection.Expected = typeof(MqttPubCompPacket);
                    break;
            }
        }
    }

    void Receive(Connection connection, MqttPacket packet)
    {
        lock (_sync)
        {
            if (_current != connection || _closing) return;
            if (!connection.Accepted && packet is not MqttConnAckPacket)
                throw Malformed(connection);
            switch (packet)
            {
                case MqttConnAckPacket ack:
                    if (connection.Accepted) throw Malformed(connection);
                    byte result = _options.Version == MqttVersion.V5 ? (byte)ack.ReasonCode : (byte)ack.ReturnCode;
                    if (result != 0) { connection.ConnectRejection = result; break; }
                    connection.Accepted = true;
                    if (!ack.IsSessionPresent || !_options.PersistentSession) _qos2.Clear();
                    break;
                case MqttSubAckPacket or MqttPubAckPacket or MqttPubRecPacket or MqttPubCompPacket:
                    if (connection.Expected != packet.GetType() ||
                        ((MqttPacketWithIdentifier)packet).PacketIdentifier != connection.PacketId)
                        throw Malformed(connection);
                    connection.Expected = null;
                    switch (packet)
                    {
                        case MqttPubRecPacket rec:
                            if (!Enum.IsDefined(rec.ReasonCode)) throw Malformed(connection);
                            if ((byte)rec.ReasonCode >= 128) connection.RejectedPubRec = (byte)rec.ReasonCode;
                            break;
                        case MqttPubCompPacket comp:
                            if (!Enum.IsDefined(comp.ReasonCode)) throw Malformed(connection);
                            if ((byte)comp.ReasonCode >= 128) connection.FailedPubComp = (byte)comp.ReasonCode;
                            break;
                        case MqttPubAckPacket pub when !Enum.IsDefined(pub.ReasonCode):
                        case MqttSubAckPacket sub when sub.ReasonCodes.Count != _inbound.Count:
                            throw Malformed(connection);
                    }
                    break;
                case MqttPubRelPacket release:
                    if (release.PacketIdentifier == 0) throw Malformed(connection);
                    _qos2.Remove(release.PacketIdentifier);
                    break;
                case MqttPublishPacket message:
                    // MQTTnet owns the wire acknowledgements. Bound its internal hand-off queue too.
                    if (Interlocked.Increment(ref connection.Queued) > _options.SdkQueueCapacity)
                        throw Overload(connection);
                    var qos = (MqttQos)message.QualityOfServiceLevel;
                    if (!Enum.IsDefined(qos) || (qos == MqttQos.AtMostOnce ? message.Dup : message.PacketIdentifier == 0) ||
                        message.TopicAlias != 0 || string.IsNullOrEmpty(message.Topic) || message.Topic.Contains('+') ||
                        message.Topic.Contains('#') || message.Topic.Contains('\0'))
                        throw Malformed(connection);
                    if (qos == MqttQos.ExactlyOnce)
                    {
                        if (message.Dup && _qos2.Contains(message.PacketIdentifier))
                        {
                            Interlocked.Increment(ref _duplicates);
                            return;
                        }
                        if (_qos2.Count >= 1024) throw Overload(connection);
                        if (!_qos2.Add(message.PacketIdentifier)) throw Malformed(connection);
                    }
                    if (!_inbound.TryGetValue(message.Topic, out var route))
                    {
                        Interlocked.Increment(ref _ignored);
                        return;
                    }
                    if (qos > route.Qos) throw Malformed(connection);
                    var delivery = new MqttDelivery(route.Id, route.Name, message.Payload.ToArray(), qos,
                        message.Retain, message.Dup, message.PacketIdentifier, Now, _generation + (connection.Ready ? 0 : 1));
                    if (connection.Ready) _messages.Writer.TryWrite(delivery);
                    else if (connection.Early.Count < _options.QueueCapacity) connection.Early.Enqueue(delivery);
                    else throw Overload(connection);
                    break;
            }
        }
    }

    static Exception Malformed(Connection connection)
    {
        connection.PacketError = new(PlcErrorKind.Frame, "Invalid MQTT packet, identifier or exchange order.");
        return new MqttProtocolViolationException(connection.PacketError.Message);
    }

    static Exception Overload(Connection connection)
    {
        connection.PacketError = new(PlcErrorKind.Capacity, "MQTT inbound work limit exceeded.");
        return new MqttProtocolViolationException(connection.PacketError.Message);
    }

    public async Task<MqttPublication> PublishAsync(string id, ReadOnlyMemory<byte> payload,
        bool retain = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(id);
        bool dispatched = false;
        try
        {
            if (!_byId.TryGetValue(id, out var route) || route.Direction == MqttDirection.Subscribe)
                throw PlcException.Address("No publish route for MQTT ID.");
            // Five bytes for the maximum fixed header, two for topic length, two for an identifier,
            // and one for the empty MQTT 5 property list.
            int overhead = 7 + MqttConfiguration.TextSize(route.Name, 1024, "topic") +
                (route.Qos == MqttQos.AtMostOnce ? 0 : 2) + (_options.Version == MqttVersion.V5 ? 1 : 0);
            if (payload.Length > _options.MaxPacketBytes - overhead)
                throw PlcException.Capacity("MQTT publication exceeds configured maximum.");
            return await _gate.RunAsync(async ct =>
            {
                var connection = _current;
                if (connection is not { Ready: true, Client.IsConnected: true })
                    throw new PlcException(new(PlcErrorKind.Disconnected, "Connect before publishing."));
                var broker = connection.Negotiated!;
                if (_options.Version == MqttVersion.V5)
                {
                    if ((int)route.Qos > (int)broker.MaximumQoS || retain && !broker.RetainAvailable)
                        throw PlcException.Unsupported("The broker does not support the requested QoS or retain option.");
                    if (broker.MaximumPacketSize is > 0 && payload.Length + overhead > broker.MaximumPacketSize)
                        throw PlcException.Capacity("MQTT publication exceeds broker maximum.");
                }

                var message = new MqttApplicationMessageBuilder().WithTopic(route.Name).WithPayload(payload.ToArray())
                    .WithQualityOfServiceLevel((MqttQualityOfServiceLevel)route.Qos).WithRetainFlag(retain).Build();
                try
                {
                    ct.ThrowIfCancellationRequested();
                    dispatched = true;
                    var response = await connection.Client.PublishAsync(message, ct).ConfigureAwait(false);
                    if (connection.FailedPubComp is byte missing)
                        return new MqttPublication(id, MqttPublishOutcome.Unknown,
                            new(PlcErrorKind.Device, "MQTT broker lost publication state.", missing), Now,
                            response.PacketIdentifier, missing);
                    byte code = (byte)response.ReasonCode;
                    if (code >= 128)
                        return new MqttPublication(id, MqttPublishOutcome.Rejected,
                            new(PlcErrorKind.Device, "Broker rejected MQTT publication.", code), Now, response.PacketIdentifier, code);
                    bool qos0 = route.Qos == MqttQos.AtMostOnce;
                    return new MqttPublication(id, qos0 ? MqttPublishOutcome.Sent : MqttPublishOutcome.Acknowledged,
                        null, Now, response.PacketIdentifier, qos0 ? null : code);
                }
                catch (Exception ex)
                {
                    if (connection.RejectedPubRec is byte code)
                        return new MqttPublication(id, MqttPublishOutcome.Rejected,
                            new(PlcErrorKind.Device, "Broker rejected MQTT publication.", code), Now, connection.PacketId, code);
                    var error = connection.PacketError ?? Failure(ex);
                    // A fresh MQTTnet client restarts packet identifiers. Never attach it to a broker
                    // session with an unconfirmed outbound exchange and silently reuse that identifier.
                    if (dispatched && route.Qos != MqttQos.AtMostOnce && _options.PersistentSession)
                        _clearSession = true;
                    await DropAsync(false, ct).ConfigureAwait(false);
                    lock (_sync)
                    {
                        _lastError = error;
                        if (!_clearSession && error.Kind is PlcErrorKind.Transport or PlcErrorKind.Timeout) StartRecovery();
                    }
                    ct.ThrowIfCancellationRequested();
                    throw new PlcException(error);
                }
            }, _options.TransactionTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (PlcException e)
        {
            return new(id, dispatched ? MqttPublishOutcome.Unknown : MqttPublishOutcome.NotSent, e.Error, Now);
        }
    }
}
