using System.Buffers.Binary;
using System.Text;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Transport;
using DBI.Drivers.Modbus.ASCII;
using DBI.Drivers.Modbus.RTU;

namespace DBI.Drivers.Modbus.Profiles;

public enum ModbusSerialMode { Rtu, Ascii }

/// <summary>One unicast serial unit on an exclusive, owned, duplex stream. Factory must supply a clean line.</summary>
public sealed class ModbusSerialClient : ModbusProfileClient
{
    readonly ModbusSerialMode _mode;
    public TimeSpan InterFrame { get; }

    public ModbusSerialClient(PlcStreamOptions connection, byte unitId, IModbusProfile profile,
        ModbusSerialMode mode, int baudRate, PlcSessionServices? services = null)
        : base(connection, unitId, profile, services)
    {
        if (unitId is 0 or > 247) throw new ArgumentOutOfRangeException(nameof(unitId));
        if (baudRate is < 300 or > 12000000) throw new ArgumentOutOfRangeException(nameof(baudRate));
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        var transport = profile as IModbusTransportProfile;
        transport?.ValidateTransport(unitId, mode);
        _mode = mode;
        // Serial Line V1.02 §2.5.1.1. Round up to whole milliseconds for Task.Delay.
        if (mode == ModbusSerialMode.Rtu)
        {
            int gap = baudRate > 19200 ? 2 : (38500 + baudRate - 1) / baudRate;
            InterFrame = TimeSpan.FromMilliseconds(Math.Max(gap, transport?.MinimumRtuGapMs ?? 0));
        }
    }

    private protected override Task<byte[]> TransactAsync(WireExchange io, byte[] frame) =>
        _mode == ModbusSerialMode.Ascii ? AsciiAsync(io, frame) : RtuAsync(io, frame);

    async Task<byte[]> RtuAsync(WireExchange io, byte[] frame)
    {
        byte[] request = [.. frame.AsSpan(6), 0, 0];
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(request.Length - 2),
            ModbusRTUMessage.ComputeCrc(request, request.Length - 2));

        // The delay is inside the transaction deadline, before TX, including the first request on a new bus.
        long start = Clock.GetTimestamp();
        do
        {
            await Task.Delay(InterFrame, Clock, io.CancellationToken).ConfigureAwait(false);
        } while (Clock.GetElapsedTime(start) < InterFrame);
        await io.SendAsync(request).ConfigureAwait(false);

        var response = new byte[256];
        int count = 0;
        while (count < 3) count += await io.ReceiveAsync(response.AsMemory(count)).ConfigureAwait(false);
        if (response[0] != request[0] || (response[1] & 0x7f) != request[1])
            throw PlcException.Frame("Wrong RTU station or function.");
        int size = (response[1] & 0x80) != 0 ? 5 : response[1] <= 4 ? response[2] + 5 : 8;
        if (size > 256) throw PlcException.Frame("Oversized RTU response.");
        while (count < size) count += await io.ReceiveAsync(response.AsMemory(count)).ConfigureAwait(false);
        if (count != size || !ModbusRTUMessage.VerifyCrc(response[..count]))
            throw PlcException.Frame("Invalid RTU length or CRC.");
        return response[1..(count - 2)];
    }

    static async Task<byte[]> AsciiAsync(WireExchange io, byte[] frame)
    {
        string request = $":{Convert.ToHexString(frame.AsSpan(6))}{ModbusASCIIMessage.ComputeLrc(frame.AsSpan(6)):X2}\r\n";
        await io.SendAsync(Encoding.ASCII.GetBytes(request)).ConfigureAwait(false);
        var line = await io.ReadLineAsync(513, "\r\n"u8.ToArray()).ConfigureAwait(false);
        if (line.Length < 7 || line.Length % 2 != 1 || line[0] != ':')
            throw PlcException.Frame("Invalid Modbus ASCII frame.");
        byte[] response;
        try { response = Convert.FromHexString(Encoding.ASCII.GetString(line, 1, line.Length - 1)); }
        catch (FormatException) { throw PlcException.Frame("Invalid Modbus ASCII hex."); }
        if (response[0] != frame[6] || ModbusASCIIMessage.ComputeLrc(response) != 0)
            throw PlcException.Frame("Invalid ASCII station or LRC.");
        return response[1..^1];
    }
}
