using DBI.Drivers.Core;
using DBI.Drivers.Core.Registers;
using static System.Buffers.Binary.BinaryPrimitives;

namespace DBI.Drivers.LS;

public enum FEnetChecksum { HeaderSum, ReservedZero }
public enum FEnetCpuEncoding { CpuFamily, XblEmtaV12 }

public sealed record FEnetOptions(PlcConnectionOptions Connection, LsCpu Cpu, WordOrder WordOrder)
{
    public FEnetChecksum Checksum { get; init; }
    public FEnetCpuEncoding CpuEncoding { get; init; }
    public byte? ExpectedModuleLocation { get; init; }
    public ushort InitialInvokeId { get; init; }
}

/// <summary>XGT dedicated server via TCP. No automatic probing of alternative CPU codes or checksum modes.</summary>
public sealed class FEnetClient : LsClient
{
    readonly FEnetOptions _options;
    readonly byte _cpuCode;
    ushort _invoke;
    readonly bool _xgb;
    int MaxBytes => _xgb ? 224 : 1400;
    public ushort? LastPlcInfo
    {
        get
        {
            int info = Volatile.Read(ref _plcInfo);
            return info < 0 ? null : (ushort)info;
        }
    }
    int _plcInfo = -1;

    public FEnetClient(FEnetOptions options, PlcSessionServices? services = null)
        : base(options.Cpu, options.WordOrder, options.Connection, services)
    {
        _options = options;
        _invoke = options.InitialInvokeId;
        _xgb = Cpu is LsCpu.XgbXbcH or LsCpu.XgbXecH;
        if (!Enum.IsDefined(options.Checksum) || !Enum.IsDefined(options.CpuEncoding) ||
            !_xgb && options.CpuEncoding == FEnetCpuEncoding.XblEmtaV12)
            throw new ArgumentException("Invalid XGT header profile.");
        _cpuCode = options.CpuEncoding == FEnetCpuEncoding.XblEmtaV12 ? (byte)0xa0 : (byte)(Cpu switch
        {
            LsCpu.XgiCpuH => 0xa4, LsCpu.XgbXbcH => 0xb0, LsCpu.XgbXecH => 0xb4, _ => 0xa0
        });
    }

    static bool BlockArea(RegisterLocation location) => !location.Bits && location.Area is "M" or "D" or "P" or "K" or "F";

    protected override int MaxRead(RegisterLocation location) => BlockArea(location) ? MaxBytes / 2 : 16;
    protected override int MaxWrite(RegisterLocation location) => MaxRead(location);

    public Task<byte[]> ReadBytesAsync(string address, int count, CancellationToken cancellationToken = default) =>
        BytesAsync(address, count, null, cancellationToken);

    public Task WriteBytesAsync(string address, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        if (data.Length > MaxBytes) throw PlcException.Capacity("XGT block too large.");
        return BytesAsync(address, data.Length, data.ToArray(), cancellationToken);
    }

    Task<byte[]> BytesAsync(string address, int count, byte[]? data, CancellationToken ct)
    {
        if (count < 1 || count > MaxBytes) throw PlcException.Capacity("Invalid XGT block size.");
        var point = LsAddress.Parse(Cpu, address, count, data != null);
        if (point.Unit != 'B') throw PlcException.Address("Expected a byte variable.");
        string name = FormattableString.Invariant($"%{point.Area}B{point.Offset}");
        return TransactAsync(new(0x14, [name], count, data), ct);
    }

    private protected override async Task<ushort[]> ExchangeAsync(RegisterLocation location, int count, ushort[]? values,
        CancellationToken ct)
    {
        bool block = BlockArea(location) && count > 1;
        int width = location.Bits ? 1 : 2;
        string[] names = block ? [LsAddress.Variable(location, continuous: true)] :
            Enumerable.Range(0, count).Select(i => LsAddress.Variable(location, i)).ToArray();
        byte[]? bytes = null;
        if (values != null)
        {
            bytes = new byte[count * width];
            for (int i = 0; i < count; i++)
                if (location.Bits) bytes[i] = (byte)values[i];
                else WriteUInt16LittleEndian(bytes.AsSpan(2 * i), values[i]);
        }
        ushort type = block ? (ushort)0x14 : location.Bits ? (ushort)0 : (ushort)2;
        var data = await TransactAsync(new(type, names, block ? count * width : width, bytes), ct).ConfigureAwait(false);
        if (values != null) return [];
        var result = new ushort[count];
        for (int i = 0; i < count; i++)
            result[i] = location.Bits ? data[i] : ReadUInt16LittleEndian(data.AsSpan(i * 2));
        return result;
    }

    Task<byte[]> TransactAsync(FEnetCommand command, CancellationToken ct)
    {
        var body = command.Encode();
        if (_xgb && body.Length > 256) throw PlcException.Capacity("XBL-EMTA body limit exceeded.");
        return Session.ExchangeAsync(command.Write, async io =>
        {
            ushort invoke = _invoke++;
            byte[] frame = FEnetFrame.Request(_cpuCode, invoke, _options.Checksum, body);
            await io.SendAsync(frame).ConfigureAwait(false);
            var header = new byte[20];
            await io.ReadExactlyAsync(header).ConfigureAwait(false);
            int length = FEnetFrame.Validate(header, _cpuCode, invoke, _options, command.MaxResponse);
            var response = new byte[length];
            await io.ReadExactlyAsync(response).ConfigureAwait(false);
            var data = command.Parse(response);
            Volatile.Write(ref _plcInfo, ReadUInt16LittleEndian(header.AsSpan(10)));
            return data;
        }, ct);
    }
}
