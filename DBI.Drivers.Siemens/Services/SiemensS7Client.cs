using Sharp7;

namespace DBI.Drivers.Siemens;

/// <summary>
/// Siemens S7 client built on Sharp7. Ported from the SCADA S7PlcDriver library and
/// extended for cross-platform gateway use (S7-200/CP243-1 TSAP, S7-200 SMART C/T reads,
/// V-memory aliases, block reads and big-endian value conversion).
/// </summary>
public sealed class SiemensS7Client : ISiemensS7Client
{
    internal const int MaxBlockSizeBytes = 120;
    private const int MaxBlockGapBytes = 32;

    private readonly PlcConfig _config;
    private readonly object _sync = new();
    private S7Client? _client;
    private bool _disposed;

    public SiemensS7Client(PlcConfig config)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    public bool IsConnected
    {
        get
        {
            lock (_sync)
            {
                return _client?.Connected ?? false;
            }
        }
    }

    public void Connect()
    {
        lock (_sync)
        {
            EnsureNotDisposed();
            DisconnectCore();

            var client = new S7Client();
            ConfigureClientConnection(client, _config);

            int result = _config.UseTsapConnection
                ? client.Connect()
                : client.ConnectTo(_config.Ip, _config.Rack, _config.Slot);

            if (result != 0)
            {
                string operation = _config.UseTsapConnection ? "Connect" : "ConnectTo";
                string message = $"Sharp7 {operation} failed: {client.ErrorText(result)} (code {result})";
                try
                {
                    client.Disconnect();
                }
                catch
                {
                    // Ignore cleanup errors after a failed connect.
                }

                throw new SiemensS7Exception(message, result);
            }

            _client = client;
        }
    }

    public void Disconnect()
    {
        lock (_sync)
        {
            DisconnectCore();
        }
    }

    public byte[] ReadBlock(PlcDBBlockRead block)
    {
        ArgumentNullException.ThrowIfNull(block);

        lock (_sync)
        {
            var client = RequireConnectedClient();
            int readLength = block.AreaType is PlcAreaType.Counter or PlcAreaType.Timer
                ? block.Length * 2
                : block.Length;
            return ReadBytesCore(client, block.AreaType, block.AreaNumber, block.StartAddress, readLength);
        }
    }

    public object? ReadValue(PlcTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);

        lock (_sync)
        {
            var client = RequireConnectedClient();
            PlcConverters.ParseAddress(tag.Address, tag.DataType, out var areaType, out var areaNumber, out int offset, out int bitNumber);
            string type = (tag.DataType ?? string.Empty).Trim().ToLowerInvariant();

            if (type == "bytearray")
            {
                int byteCount = Math.Max(1, tag.Length);
                return ReadBytesCore(client, areaType, areaNumber, offset, byteCount);
            }

            if (areaType is PlcAreaType.Counter or PlcAreaType.Timer)
            {
                var counterBuffer = ReadBytesCore(client, areaType, areaNumber, offset, 2);
                return PlcTypeConverter.ToUInt16(counterBuffer, 0);
            }

            int size = PlcDefine.DataType(type, tag.Length);
            var buffer = ReadBytesCore(client, areaType, areaNumber, offset, size);
            var value = SiemensS7ValueCodec.ParseValueFromBuffer(buffer, 0, bitNumber, type, tag.Length, areaType);
            if (value == null)
            {
                throw new FormatException($"Unable to parse S7 value for tag '{tag.Name}' at address '{tag.Address}'.");
            }

            return value;
        }
    }

    public void WriteValue(PlcTag tag, object value)
    {
        ArgumentNullException.ThrowIfNull(tag);

        lock (_sync)
        {
            var client = RequireConnectedClient();
            PlcConverters.ParseAddress(tag.Address, tag.DataType, out var areaType, out var areaNumber, out int offset, out int bitNumber);
            string type = (tag.DataType ?? string.Empty).Trim().ToLowerInvariant();

            if (type == "bytearray")
            {
                if (value is not byte[] rawBytes)
                {
                    throw new FormatException($"ByteArray write for tag '{tag.Name}' requires a byte[] value.");
                }

                WriteBytesCore(client, areaType, areaNumber, offset, rawBytes);
                return;
            }

            if (type == "bool")
            {
                if (bitNumber < 0)
                {
                    throw new FormatException($"Bool tag '{tag.Name}' address '{tag.Address}' must specify a bit number.");
                }

                bool boolValue = value is bool b
                    ? b
                    : bool.TryParse(value?.ToString(), out var parsed)
                        ? parsed
                        : throw new FormatException($"Cannot convert '{value}' to bool for tag '{tag.Name}'.");

                WriteBitCore(client, areaType, areaNumber, offset, bitNumber, boolValue);
                return;
            }

            var converted = SiemensS7ValueCodec.ConvertWriteValue(value, tag);
            if (converted == null)
            {
                throw new FormatException($"Cannot convert value '{value}' for tag '{tag.Name}' ({tag.DataType}).");
            }

            byte[] data = converted switch
            {
                byte by => new[] { by },
                short s => PlcTypeConverter.Int16ToBytes(s),
                ushort us => PlcTypeConverter.UInt16ToBytes(us),
                int i => PlcTypeConverter.Int32ToBytes(i),
                uint ui => PlcTypeConverter.UInt32ToBytes(ui),
                float f => PlcTypeConverter.SingleToBytes(f),
                double d => PlcTypeConverter.DoubleToBytes(d),
                byte[] bytes => bytes,
                _ => throw new NotSupportedException($"Unsupported write value type {converted.GetType()} for tag '{tag.Name}'.")
            };

            WriteBytesCore(client, areaType, areaNumber, offset, data);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            DisconnectCore();
            _disposed = true;
        }

        GC.SuppressFinalize(this);
    }

    internal static void ConfigureClientConnection(S7Client client, PlcConfig config)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(config);

        if (config.UseTsapConnection)
        {
            ushort localTsap = PlcTsap.Parse(config.LocalTsap, "Local TSAP");
            ushort remoteTsap = PlcTsap.Parse(config.RemoteTsap, "Remote TSAP");
            int configureResult = client.SetConnectionParams(config.Ip, localTsap, remoteTsap);
            if (configureResult != 0)
            {
                throw new SiemensS7Exception(
                    $"Sharp7 SetConnectionParams failed: {client.ErrorText(configureResult)} (code {configureResult})",
                    configureResult);
            }

            return;
        }

        int connectionTypeResult = client.SetConnectionType(S7Client.CONNTYPE_BASIC);
        if (connectionTypeResult != 0)
        {
            throw new SiemensS7Exception(
                $"Sharp7 SetConnectionType failed: {client.ErrorText(connectionTypeResult)} (code {connectionTypeResult})",
                connectionTypeResult);
        }
    }

    internal static string DescribeConnectionTarget(PlcConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (config.UseTsapConnection)
        {
            string localTsap = PlcTsap.TryParse(config.LocalTsap, out ushort localValue)
                ? PlcTsap.Format(localValue)
                : config.LocalTsap;
            string remoteTsap = PlcTsap.TryParse(config.RemoteTsap, out ushort remoteValue)
                ? PlcTsap.Format(remoteValue)
                : config.RemoteTsap;
            return $"{config.Ip} (Local TSAP 0x{localTsap}, Remote TSAP 0x{remoteTsap})";
        }

        return $"{config.Ip} (Rack {config.Rack}, Slot {config.Slot})";
    }

    internal static bool ShouldUseSmartDirectCounterTimerRead(PlcConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return !config.UseTsapConnection;
    }

    public static List<PlcDBBlockRead> BuildReadBlocks(IEnumerable<PlcTag> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);

        var result = new List<PlcDBBlockRead>();
        var groups = tags.GroupBy(t =>
        {
            PlcConverters.ParseAddress(t.Address, out var areaType, out var areaNumber, out _, out _);
            return (areaType, areaNumber);
        });

        foreach (var group in groups)
        {
            var areaType = group.Key.areaType;
            var areaNumber = group.Key.areaNumber;

            var sortedTags = group.Select(t =>
            {
                PlcConverters.ParseAddress(t.Address, out _, out _, out int offset, out _);
                var size = areaType is PlcAreaType.Counter or PlcAreaType.Timer
                    ? 1
                    : PlcDefine.DataType(t.DataType, t.Length);
                return new { Tag = t, Offset = offset, End = offset + size };
            }).OrderBy(x => x.Offset).ToList();

            if (sortedTags.Count == 0)
            {
                continue;
            }

            int currentStart = sortedTags[0].Offset;
            int currentEnd = sortedTags[0].End;

            foreach (var item in sortedTags.Skip(1))
            {
                // Split blocks when the gap is large or the block would exceed the
                // conservative 120-byte limit that works with S7-200/CP243-1 PDUs.
                if (item.Offset - currentEnd > MaxBlockGapBytes || item.End - currentStart > MaxBlockSizeBytes)
                {
                    result.Add(new PlcDBBlockRead
                    {
                        AreaType = areaType,
                        AreaNumber = areaNumber,
                        Length = currentEnd - currentStart,
                        StartAddress = currentStart
                    });
                    currentStart = item.Offset;
                    currentEnd = item.End;
                }
                else if (item.End > currentEnd)
                {
                    currentEnd = item.End;
                }
            }

            result.Add(new PlcDBBlockRead
            {
                AreaType = areaType,
                AreaNumber = areaNumber,
                Length = currentEnd - currentStart,
                StartAddress = currentStart
            });
        }

        return result;
    }

    private S7Client RequireConnectedClient()
    {
        var client = _client;
        if (client == null || !client.Connected)
        {
            throw new SiemensS7Exception("PLC is not connected.", S7Consts.errTCPNotConnected);
        }

        return client;
    }

    private byte[] ReadBytesCore(S7Client client, PlcAreaType areaType, int areaNumber, int start, int length)
    {
        try { return ReadConnected(client, areaType, areaNumber, start, length); }
        catch (SiemensS7Exception error) when (error.IsTransportError)
        {
            DisconnectCore();
            throw;
        }
    }

    private byte[] ReadConnected(S7Client client, PlcAreaType areaType, int areaNumber, int start, int length)
    {
        if (areaType is PlcAreaType.Counter or PlcAreaType.Timer)
        {
            if (ShouldUseSmartDirectCounterTimerRead(_config))
            {
                try
                {
                    return Sharp7S7200SmartCompat.ReadCounterOrTimer(client, areaType, start, length);
                }
                catch (Exception directReadEx) when (directReadEx is not SiemensS7Exception { IsTransportError: true })
                {
                    try
                    {
                        return ReadBytesViaSharp7(client, areaType, areaNumber, start, length);
                    }
                    catch (Exception sharp7Ex)
                    {
                        int code = sharp7Ex is SiemensS7Exception s7Ex ? s7Ex.Code : S7Consts.errCliInvalidPlcAnswer;
                        throw new SiemensS7Exception(
                            $"S7-200 SMART direct {areaType} read failed: {directReadEx.Message} | Sharp7 native fallback failed: {sharp7Ex.Message}",
                            code,
                            sharp7Ex);
                    }
                }
            }

            return ReadBytesViaSharp7(client, areaType, areaNumber, start, length);
        }

        return ReadBytesViaSharp7(client, areaType, areaNumber, start, length);
    }

    private static byte[] ReadBytesViaSharp7(S7Client client, PlcAreaType areaType, int areaNumber, int start, int length)
    {
        S7WordLength wordLen;
        int amount;

        if (areaType == PlcAreaType.Counter)
        {
            wordLen = S7WordLength.Counter;
            amount = length / 2;
        }
        else if (areaType == PlcAreaType.Timer)
        {
            wordLen = S7WordLength.Timer;
            amount = length / 2;
        }
        else
        {
            wordLen = S7WordLength.Byte;
            amount = length;
        }

        if (amount <= 0)
        {
            return Array.Empty<byte>();
        }

        int width = wordLen is S7WordLength.Counter or S7WordLength.Timer ? 2 : 1;
        int limit = (client.PduSizeNegotiated - 18) / width;
        if (limit < 1) throw new SiemensS7Exception("Invalid negotiated S7 PDU.", S7Consts.errCliNegotiatingPDU);
        byte[] buffer = new byte[amount * width];
        for (int offset = 0; offset < amount; offset += limit)
        {
            int count = Math.Min(limit, amount - offset);
            var part = count == amount ? buffer : new byte[count * width];
            int result = client.ReadArea(MapArea(areaType), areaNumber, start + offset, count, wordLen, part);
            if (result != 0)
                throw new SiemensS7Exception(
                    $"ReadArea failed: {client.ErrorText(result)} (code {result}) for {areaType}:{areaNumber}:{start}:{length}",
                    result);
            Sharp7S7200SmartCompat.ValidateReadReply(client, part.Length);
            if (part != buffer) part.CopyTo(buffer, offset * width);
        }

        return buffer;
    }

    private static void WriteBytesCore(S7Client client, PlcAreaType areaType, int areaNumber, int start, byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return;
        }

        int result = client.WriteArea(MapArea(areaType), areaNumber, start, bytes.Length, S7WordLength.Byte, bytes);
        if (result != 0)
        {
            throw new SiemensS7Exception(
                $"WriteArea failed: {client.ErrorText(result)} (code {result}) for {areaType}:{areaNumber}:{start}",
                result);
        }
    }

    private static void WriteBitCore(S7Client client, PlcAreaType areaType, int areaNumber, int offset, int bitNumber, bool value)
    {
        int start = offset * 8 + bitNumber;
        byte[] data = { value ? (byte)1 : (byte)0 };
        int result = client.WriteArea(MapArea(areaType), areaNumber, start, 1, S7WordLength.Bit, data);
        if (result != 0)
        {
            throw new SiemensS7Exception(
                $"WriteArea failed: {client.ErrorText(result)} (code {result}) for bit {areaType}:{areaNumber}:{offset}.{bitNumber}",
                result);
        }
    }

    private static S7Area MapArea(PlcAreaType areaType)
    {
        return areaType switch
        {
            PlcAreaType.DataBlock => S7Area.DB,
            PlcAreaType.Memory => S7Area.MK,
            PlcAreaType.Input => S7Area.PE,
            PlcAreaType.Output => S7Area.PA,
            PlcAreaType.Counter => S7Area.CT,
            PlcAreaType.Timer => S7Area.TM,
            _ => throw new NotSupportedException($"PLC area {areaType} is not supported.")
        };
    }

    private void DisconnectCore()
    {
        var client = _client;
        _client = null;
        if (client == null)
        {
            return;
        }

        try
        {
            if (client.Connected)
            {
                client.Disconnect();
            }
        }
        catch
        {
            // Ignore cleanup errors during disconnect/dispose.
        }
    }

    private void EnsureNotDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(SiemensS7Client));
        }
    }
}
