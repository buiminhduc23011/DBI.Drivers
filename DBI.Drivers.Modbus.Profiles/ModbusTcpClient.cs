using System.Buffers.Binary;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;

namespace DBI.Drivers.Modbus.Profiles;

/// <summary>One unit per client. Request IDs are assigned by the legacy Modbus TCP builder.</summary>
public sealed class ModbusTcpClient : ModbusProfileClient
{
    public ModbusTcpClient(PlcConnectionOptions connection, byte unitId, IModbusProfile profile,
        PlcSessionServices? services = null)
        : base(connection, unitId, profile, services)
        => (profile as IModbusTransportProfile)?.ValidateTransport(unitId, null);

    private protected override async Task<byte[]> TransactAsync(WireExchange io, byte[] frame)
    {
        await io.SendAsync(frame).ConfigureAwait(false);
        var mbap = new byte[7];
        await io.ReadExactlyAsync(mbap).ConfigureAwait(false);
        int length = BinaryPrimitives.ReadUInt16BigEndian(mbap.AsSpan(4));
        if (length is < 2 or > 254 || mbap[6] != frame[6] || !mbap.AsSpan(0, 4).SequenceEqual(frame.AsSpan(0, 4)))
            throw PlcException.Frame("Invalid MBAP transaction, protocol, length or unit.");
        var pdu = new byte[length - 1];
        await io.ReadExactlyAsync(pdu).ConfigureAwait(false);
        return pdu;
    }
}
