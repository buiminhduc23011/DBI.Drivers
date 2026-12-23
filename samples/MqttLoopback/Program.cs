using System.Text;
using DBI.Drivers.Mqtt;
using Samples.Mqtt;

using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
var ct = stop.Token;
await using var broker = new MqttBroker();
await broker.StartAsync();
var settings = new MqttConfiguration("127.0.0.1", broker.Port, "demo-client", MqttVersion.V5)
{
    Tls = broker.Trust(), Credentials = broker.Login(), PersistentSession = true, SessionExpirySeconds = 60
};
await using var topics = new MqttTopicClient(settings,
    [new("level", "demo/tank/level", MqttDirection.Both, MqttQos.AtLeastOnce)]);
await topics.ConnectAsync(ct);
var ack = await topics.PublishAsync("level", "21.5"u8.ToArray(), retain: true, cancellationToken: ct);
if (ack.Outcome != MqttPublishOutcome.Acknowledged) throw new InvalidDataException($"MQTT {ack.Outcome} {ack.Error?.Message}");
var change = await topics.Messages.ReadAsync(ct);
await topics.ReconnectAsync(ct);
if (Encoding.UTF8.GetString(change.Payload.Span) != "21.5" || !topics.SessionPresent ||
    broker.Subscriptions != 1) throw new InvalidDataException("MQTT data or session mismatch.");
Console.WriteLine($"TLS MQTT 5, {change.Topic} = {Encoding.UTF8.GetString(change.Payload.Span)}, session resumed, QoS {(int)change.Qos}");
