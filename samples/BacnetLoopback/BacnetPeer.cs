using System.IO.BACnet;
using System.IO.BACnet.Serialize;
using System.Net;
using System.Net.Sockets;
using static System.Buffers.Binary.BinaryPrimitives;
using static System.IO.BACnet.BacnetConfirmedServices;
using static System.IO.BACnet.BacnetPduTypes;

namespace Samples.Bacnet;

/// <summary>Independent application codec and a direct UDP loopback peer. No discovery or broadcast.</summary>
internal sealed class BacnetPeer : IAsyncDisposable
{
    readonly UdpClient _udp = new(new IPEndPoint(IPAddress.Loopback, 0));
    readonly CancellationTokenSource _stop = new();
    readonly Task _worker;
    readonly BacnetObjectId _object = new(BacnetObjectTypes.OBJECT_ANALOG_VALUE, 3);
    readonly Dictionary<uint, IPEndPoint> _leases = [];
    float _value = 17.5f;

    public BacnetPeer() => _worker = ServeAsync(_stop.Token);

    public int Port => ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;
    public volatile int Writes, SingleReads, MultipleReads, Subscriptions, Cancellations;
    public volatile byte LastPriority;

    async Task ServeAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var datagram = await _udp.ReceiveAsync(ct);
                var remote = datagram.RemoteEndPoint;
                var data = datagram.Buffer;
                if (!IPAddress.IsLoopback(remote.Address) || data.Length < 10 ||
                    !data.AsSpan(0, 2).SequenceEqual(new byte[] { 0x81, 10 }) ||
                    ReadUInt16BigEndian(data.AsSpan(2)) != data.Length || data[4] != 1 || data[5] != 4 ||
                    APDU.DecodeConfirmedServiceRequest(data, 6, out var type, out var service, out _, out var mtu,
                        out byte id, out _, out _) != 4 || type != PDU_TYPE_CONFIRMED_SERVICE_REQUEST ||
                    mtu != BacnetMaxAdpu.MAX_APDU480) throw new InvalidDataException("Bad BACnet/IP request.");
                int n = data.Length - 10;
                var reply = new EncodeBuffer();
                switch (service)
                {
                    case SERVICE_CONFIRMED_READ_PROPERTY:
                        SingleReads++;
                        if (Services.DecodeReadProperty(data, 10, n, out var obj, out var property) <= 0)
                            throw new InvalidDataException("Bad property.");
                        if (!obj.Equals(_object))
                        {
                            APDU.EncodeError(reply, PDU_TYPE_ERROR, service, id);
                            Services.EncodeError(reply, BacnetErrorClasses.ERROR_CLASS_OBJECT,
                                BacnetErrorCodes.ERROR_CODE_UNKNOWN_OBJECT);
                        }
                        else
                        {
                            APDU.EncodeComplexAck(reply, PDU_TYPE_COMPLEX_ACK, service, id);
                            Services.EncodeReadPropertyAcknowledge(reply, obj, property.propertyIdentifier,
                                property.propertyArrayIndex, Value(property).value);
                        }
                        break;
                    case SERVICE_CONFIRMED_READ_PROP_MULTIPLE:
                        MultipleReads++;
                        if (Services.DecodeReadPropertyMultiple(data, 10, n, out var list) <= 0 ||
                            list.Any(x => !x.objectIdentifier.Equals(_object)))
                            throw new InvalidDataException("Bad object list.");
                        APDU.EncodeComplexAck(reply, PDU_TYPE_COMPLEX_ACK, service, id);
                        Services.EncodeReadPropertyMultipleAcknowledge(reply, list.Select(group =>
                            new BacnetReadAccessResult(group.objectIdentifier,
                                group.propertyReferences.Select(Value).ToList())).ToList());
                        break;
                    case SERVICE_CONFIRMED_WRITE_PROPERTY:
                        var source = new BacnetAddress(BacnetAddressTypes.IP, remote.ToString());
                        if (Services.DecodeWriteProperty(source, data, 10, n, out var dest, out var part) <= 0 ||
                            !dest.Equals(_object) || part.property.propertyIdentifier != 85 || part.value.Count != 1 ||
                            part.value[0].Value is not float value) throw new InvalidDataException("Bad write.");
                        Writes++;
                        LastPriority = part.priority;
                        _value = value;
                        APDU.EncodeSimpleAck(reply, PDU_TYPE_SIMPLE_ACK, service, id);
                        await SendAsync(reply, remote, ct);
                        foreach (var lease in _leases) await NotifyAsync(lease.Key, lease.Value, ct);
                        continue;
                    case SERVICE_CONFIRMED_SUBSCRIBE_COV:
                        if (Services.DecodeSubscribeCOV(data, 10, n, out var process, out var target, out var cancel,
                            out var confirmed, out var lifetime) <= 0 || !target.Equals(_object))
                            throw new InvalidDataException("Bad COV request.");
                        if (cancel)
                        {
                            if (!_leases.Remove(process, out var previous) || !previous.Equals(remote))
                                throw new InvalidDataException("Wrong subscription address.");
                            Cancellations++;
                        }
                        else
                        {
                            if (confirmed || lifetime == 0) throw new InvalidDataException("Bad COV settings.");
                            Subscriptions++;
                            _leases[process] = remote;
                        }
                        APDU.EncodeSimpleAck(reply, PDU_TYPE_SIMPLE_ACK, service, id);
                        await SendAsync(reply, remote, ct);
                        if (!cancel) await NotifyAsync(process, remote, ct);
                        continue;
                    default: throw new InvalidDataException("Unknown service.");
                }
                await SendAsync(reply, remote, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    BacnetPropertyValue Value(BacnetPropertyReference p) => new()
    {
        property = p,
        value = [p.propertyIdentifier switch
        {
            85 => new BacnetValue(_value),
            77 => new BacnetValue("Loopback"),
            _ => throw new InvalidDataException("Unknown property.")
        }]
    };

    Task NotifyAsync(uint process, IPEndPoint remote, CancellationToken ct)
    {
        var buffer = new EncodeBuffer();
        APDU.EncodeUnconfirmedServiceRequest(buffer, PDU_TYPE_UNCONFIRMED_SERVICE_REQUEST,
            BacnetUnconfirmedServices.SERVICE_UNCONFIRMED_COV_NOTIFICATION);
        Services.EncodeCOVNotifyUnconfirmed(buffer, process, 42, _object, 1, [Value(new BacnetPropertyReference(85u))]);
        return SendAsync(buffer, remote, ct);
    }

    async Task SendAsync(EncodeBuffer apdu, IPEndPoint remote, CancellationToken ct)
    {
        byte[] data = [0x81, 10, 0, 0, 1, 0, .. apdu.ToArray()];
        WriteUInt16BigEndian(data.AsSpan(2), (ushort)data.Length);
        await _udp.SendAsync(data, remote, ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        try { await _worker; }
        finally { _udp.Dispose(); _stop.Dispose(); }
    }
}
