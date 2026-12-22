using System.Buffers.Binary;
using System.Globalization;
using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;
using DBI.Drivers.Core.Transport;
using DBI.Drivers.Omron.DataTypes;

namespace DBI.Drivers.Omron.Fins;

/// <summary>CS/CJ CPU memory commands. FINS address fields and word data are big endian.</summary>
public abstract class FinsMemoryClient : WireRegisterClient
{
    readonly int _readBytes;
    readonly int _writeBytes;
    readonly int _emBanks;

    private protected FinsMemoryClient(PlcConnectionOptions connection, PlcSessionServices services,
        int readBytes, int writeBytes, int emBanks)
        : base(new(ByteOrder.BigEndian, WordOrder.LowFirst), connection, services)
    {
        if (emBanks is < 0 or > OmronAddressMap.MAX_EM_BANK + 1) throw new ArgumentOutOfRangeException(nameof(emBanks));
        (_readBytes, _writeBytes, _emBanks) = (readBytes, writeBytes, emBanks);
    }

    protected override RegisterLocation Resolve(PlcTagRequest tag, int units, bool write)
    {
        string address = tag.Address;
        if (address.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or ':')) ||
            address.Count(c => c == '.') > 1 || address.Length > 32)
            throw PlcException.Address("Invalid CS/CJ address.");
        try
        {
            var (area, index, offset, bank) = OmronAddressMap.ParseAddress(address);
            if (area == OmronMemoryArea.EM && (!address.Contains(':') || bank >= _emBanks))
                throw PlcException.Address("An enabled EM bank is required.");
            bool bits = tag.DataType == PlcDataType.Bool;
            bool timer = area is OmronMemoryArea.TIM or OmronMemoryArea.CNT;
            if (timer)
            {
                if (write || address.Contains('.') || !bits && tag.DataType != PlcDataType.UInt16)
                    throw PlcException.Unsupported("TIM/CNT allow read-only completion flags or raw UInt16 PV.");
            }
            else if (bits != address.Contains('.'))
                throw PlcException.Address("Use a word.bit address only for Bool.");
            if (write && area == OmronMemoryArea.AR && index < 448)
                throw PlcException.Address("A0 through A447 are read-only.");
            var last = bits && !timer ? (offset + units - 1) / 16 : units - 1;
            OmronAddressMap.ValidateAddress(area, index + last);
            if (area == OmronMemoryArea.AR && index < 448 && index + last >= 448)
                throw PlcException.Address("Do not span the auxiliary read-only boundary.");
            byte code = bits ? OmronAddressMap.GetBitAreaCode(area, bank) : OmronAddressMap.GetWordAreaCode(area, bank);
            int word = OmronAddressMap.GetWireAddress(area, index);
            int start = bits && !timer ? word * 16 + offset : word;
            // A separate planner key prevents merging two adjacent ranges with different permissions.
            string key = code.ToString("X2", CultureInfo.InvariantCulture) + (area == OmronMemoryArea.AR && index < 448 ? "RO" : "");
            return new(key, start, bits);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
        { throw PlcException.Address("Invalid CS/CJ address or span."); }
    }

    protected override int MaxRead(RegisterLocation location) => _readBytes / (location.Bits ? 1 : 2);
    protected override int MaxWrite(RegisterLocation location) => _writeBytes / (location.Bits ? 1 : 2);

    protected override Task<ushort[]> ReadBlockAsync(RegisterLocation location, int units, CancellationToken ct) =>
        ExchangeAsync(location, units, null, ct);
    protected override Task WriteBlockAsync(RegisterLocation location, ushort[] values, CancellationToken ct) =>
        ExchangeAsync(location, values.Length, values, ct);

    Task<ushort[]> ExchangeAsync(RegisterLocation location, int units, ushort[]? values, CancellationToken ct) =>
        Session.ExchangeAsync(values != null, async io =>
        {
            var request = Command(location, units, values);
            var response = await TransactAsync(io, request).ConfigureAwait(false);
            return Parse(response, request[1], location.Bits, values == null ? units : 0);
        }, ct);

    private protected abstract Task<byte[]> TransactAsync(WireExchange io, byte[] command);

    static byte[] Command(RegisterLocation location, int units, ushort[]? values)
    {
        byte code = byte.Parse(location.Area.AsSpan(0, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        bool bitAddress = location.Bits && code != OmronAddressMap.TIM_STATUS;
        var cmd = new byte[8 + (values == null ? 0 : units * (location.Bits ? 1 : 2))];
        cmd[0] = 1;
        cmd[1] = values == null ? (byte)1 : (byte)2;
        cmd[2] = code;
        BinaryPrimitives.WriteUInt16BigEndian(cmd.AsSpan(3), (ushort)(bitAddress ? location.Start / 16 : location.Start));
        cmd[5] = bitAddress ? (byte)(location.Start % 16) : (byte)0;
        BinaryPrimitives.WriteUInt16BigEndian(cmd.AsSpan(6), (ushort)units);
        if (values != null)
            for (int i = 0; i < units; i++)
            {
                if (location.Bits) cmd[8 + i] = (byte)values[i];
                else BinaryPrimitives.WriteUInt16BigEndian(cmd.AsSpan(8 + 2 * i), values[i]);
            }
        return cmd;
    }

    static ushort[] Parse(ReadOnlySpan<byte> response, byte sub, bool bits, int count)
    {
        if (response.Length < 4 || response[0] != 1 || response[1] != sub)
            throw PlcException.Frame("FINS command echo mismatch.");
        uint code = BinaryPrimitives.ReadUInt16BigEndian(response[2..]);
        if (code != 0)
        {
            if ((code & 0x8000) != 0)
            {
                if (response.Length != 6) throw PlcException.Frame("Missing FINS network relay error details.");
                throw PlcException.Device(code, $"FINS relay error at network {response[4]}, node {response[5]}.");
            }
            // W342 §5-1-3: 0040 can accompany a completed command (e.g. battery alarm).
            if ((code & ~0xC0u) == 0)
            {
                if (response.Length != 4 && response.Length != 4 + count * (bits ? 1 : 2))
                    throw PlcException.Frame("Invalid FINS CPU alarm payload.");
                throw new PlcException(new(PlcErrorKind.Device, "CPU alarm, verify memory before continuing.", code),
                    writeMayHaveExecuted: sub == 2);
            }
            if (response.Length != 4) throw PlcException.Frame("Unexpected FINS error payload.");
            throw PlcException.Device(code, "FINS end code.");
        }
        if (response.Length != 4 + count * (bits ? 1 : 2)) throw PlcException.Frame("Wrong FINS data length.");
        var result = new ushort[count];
        for (int i = 0; i < count; i++)
        {
            if (!bits) result[i] = BinaryPrimitives.ReadUInt16BigEndian(response[(4 + i * 2)..]);
            else if (response[4 + i] <= 1) result[i] = response[4 + i];
            else throw PlcException.Frame("Invalid FINS bit value.");
        }
        return result;
    }
}
