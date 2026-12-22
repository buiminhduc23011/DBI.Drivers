using DBI.Drivers.Omron.Comm;
using DBI.Drivers.Omron.Converters;
using DBI.Drivers.Omron.DataTypes;
using DBI.Drivers.Omron.Interfaces;
using DBI.Drivers.Omron.TCP;

namespace DBI.Drivers.Omron;

/// <summary>
/// Main client class for Omron PLC communication via FINS protocol.
/// Wraps IFinsMaster with typed read/write methods, thread safety,
/// auto-reconnect, and string-based address parsing.
/// Mirrors DeltaClient from DBI.Drivers.Delta.PLC.
/// </summary>
public class OmronClient : IOmronClient
{
    // ─── Constants ───
    private const int MAX_WORDS_PER_REQUEST = 499;  // Safe for all Omron models
    private const int MAX_BITS_PER_REQUEST = 999;   // Conservative cap; PLC end code is final authority
    private const int DEFAULT_RECONNECT_INTERVAL = 3000;
    private const int FINS_DEFAULT_PORT = 9600;

    // ─── Private Fields ───
    private readonly string _ipOrPort;
    private readonly int _portOrBaud;
    private readonly OmronConnectionType _connectionType;

    private IFinsMaster? _master;
    private readonly SemaphoreSlim _masterLock = new(1, 1);
    private readonly object _reconnectLock = new();
    private CancellationTokenSource? _ctsReconnect;
    private bool _disposed;

    // ─── Public Properties ───
    public bool IsConnected => _master?.IsConnected ?? false;

    /// <summary>Connected master, or throws if Connect() has not been called.</summary>
    private IFinsMaster Master =>
        _master ?? throw new InvalidOperationException("Not connected. Call Connect() first.");
    public bool AutoReconnect { get; set; }
    public int ReconnectInterval { get; set; } = DEFAULT_RECONNECT_INTERVAL;
    public int MaxRetry { get; set; } = -1;

    // ─── Constructors ───

    /// <summary>
    /// Create OmronClient for FINS/TCP connection.
    /// </summary>
    /// <param name="ipAddress">PLC IP address.</param>
    /// <param name="port">FINS/TCP port (default 9600).</param>
    /// <param name="connectionType">Connection type (default FinsTcp).</param>
    public OmronClient(string ipAddress, int port = FINS_DEFAULT_PORT,
        OmronConnectionType connectionType = OmronConnectionType.FinsTcp)
    {
        _ipOrPort = ipAddress ?? throw new ArgumentNullException(nameof(ipAddress));
        _portOrBaud = port;
        _connectionType = connectionType;
    }

    // ═══════════════════════════════════════════════════════════════
    // CONNECTION MANAGEMENT
    // ═══════════════════════════════════════════════════════════════

    public void Connect()
    {
        if (IsConnected)
            return;

        // Drop any stale master (e.g., after a previous failed Connect) so its socket isn't leaked.
        if (_master != null)
        {
            try { _master.Dispose(); } catch { /* best effort */ }
            _master = null;
        }

        IFinsMaster master = _connectionType switch
        {
            OmronConnectionType.FinsTcp => new FinsTcpMaster(_ipOrPort, _portOrBaud),
            _ => throw new NotSupportedException($"Connection type '{_connectionType}' is not yet supported.")
        };

        try
        {
            master.Connect();
        }
        catch
        {
            master.Dispose();
            throw;
        }

        _master = master;

        if (AutoReconnect)
            StartReconnectLoop();
    }

    public void Disconnect()
    {
        lock (_reconnectLock)
        {
            _ctsReconnect?.Cancel();
            _ctsReconnect?.Dispose();
            _ctsReconnect = null;
        }

        _master?.Disconnect();
    }

    /// <summary>
    /// Background reconnect loop with cancellation support.
    /// Copied pattern from DeltaClient.
    /// </summary>
    private void StartReconnectLoop()
    {
        lock (_reconnectLock)
        {
            if (_ctsReconnect != null) return;
            _ctsReconnect = new CancellationTokenSource();
        }

        var token = _ctsReconnect!.Token;

        Task.Run(async () =>
        {
            int retryCount = 0;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(ReconnectInterval, token);

                    if (!IsConnected)
                    {
                        if (MaxRetry >= 0 && retryCount >= MaxRetry)
                            break;

                        _masterLock.Wait(token);
                        try
                        {
                            // Re-check under the lock — another thread may have reconnected.
                            if (!IsConnected)
                            {
                                _master?.Disconnect();
                                _master?.Connect();
                            }
                            retryCount = 0; // Reset on success
                        }
                        finally
                        {
                            _masterLock.Release();
                        }
                    }
                    else
                    {
                        retryCount = 0;
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    retryCount++;
                }
            }
        }, token);
    }

    // ═══════════════════════════════════════════════════════════════
    // DM (Data Memory) — WORD ACCESS
    // ═══════════════════════════════════════════════════════════════

    public short[] ReadDM(int start, int count)
    {
        OmronAddressMap.ValidateRange(OmronMemoryArea.DM, start, count);
        ValidateWordCount(count);

        _masterLock.Wait();
        try
        {
            byte[] raw = Master.MemoryAreaRead(OmronAddressMap.DM_WORD, (ushort)start, 0x00, (ushort)count);
            return WordConverter.ToInt16ArrayFromBytes(raw);
        }
        finally { _masterLock.Release(); }
    }

    public void WriteDM(int start, short[] values)
    {
        OmronAddressMap.ValidateRange(OmronMemoryArea.DM, start, values.Length);
        ValidateWordCount(values.Length);

        byte[] data = WordConverter.ToBigEndianBytes(WordConverter.FromInt16Array(values));

        _masterLock.Wait();
        try
        {
            Master.MemoryAreaWrite(OmronAddressMap.DM_WORD, (ushort)start, 0x00, (ushort)values.Length, data);
        }
        finally { _masterLock.Release(); }
    }

    public int ReadDMInt(int start)
    {
        OmronAddressMap.ValidateRange(OmronMemoryArea.DM, start, 2);

        _masterLock.Wait();
        try
        {
            byte[] raw = Master.MemoryAreaRead(OmronAddressMap.DM_WORD, (ushort)start, 0x00, 2);
            return DoubleWordConverter.ToInt32FromBytes(raw);
        }
        finally { _masterLock.Release(); }
    }

    public int[] ReadDMIntArray(int start, int count)
    {
        OmronAddressMap.ValidateRange(OmronMemoryArea.DM, start, count * 2);
        ValidateWordCount(count * 2);

        _masterLock.Wait();
        try
        {
            byte[] raw = Master.MemoryAreaRead(OmronAddressMap.DM_WORD, (ushort)start, 0x00, (ushort)(count * 2));
            ushort[] words = WordConverter.FromBigEndianBytes(raw);
            return DoubleWordConverter.ToInt32Array(words);
        }
        finally { _masterLock.Release(); }
    }

    public void WriteDMInt(int start, int value)
    {
        OmronAddressMap.ValidateRange(OmronMemoryArea.DM, start, 2);
        byte[] data = DoubleWordConverter.ToBytes(value);

        _masterLock.Wait();
        try
        {
            Master.MemoryAreaWrite(OmronAddressMap.DM_WORD, (ushort)start, 0x00, 2, data);
        }
        finally { _masterLock.Release(); }
    }

    public void WriteDMIntArray(int start, int[] values)
    {
        OmronAddressMap.ValidateRange(OmronMemoryArea.DM, start, values.Length * 2);
        ValidateWordCount(values.Length * 2);
        ushort[] words = DoubleWordConverter.FromInt32Array(values);
        byte[] data = WordConverter.ToBigEndianBytes(words);

        _masterLock.Wait();
        try
        {
            Master.MemoryAreaWrite(OmronAddressMap.DM_WORD, (ushort)start, 0x00, (ushort)(values.Length * 2), data);
        }
        finally { _masterLock.Release(); }
    }

    public float ReadDMFloat(int start)
    {
        OmronAddressMap.ValidateRange(OmronMemoryArea.DM, start, 2);

        _masterLock.Wait();
        try
        {
            byte[] raw = Master.MemoryAreaRead(OmronAddressMap.DM_WORD, (ushort)start, 0x00, 2);
            return FloatConverter.ToFloatFromBytes(raw);
        }
        finally { _masterLock.Release(); }
    }

    public float[] ReadDMFloatArray(int start, int count)
    {
        OmronAddressMap.ValidateRange(OmronMemoryArea.DM, start, count * 2);
        ValidateWordCount(count * 2);

        _masterLock.Wait();
        try
        {
            byte[] raw = Master.MemoryAreaRead(OmronAddressMap.DM_WORD, (ushort)start, 0x00, (ushort)(count * 2));
            ushort[] words = WordConverter.FromBigEndianBytes(raw);
            return FloatConverter.ToFloatArray(words);
        }
        finally { _masterLock.Release(); }
    }

    public void WriteDMFloat(int start, float value)
    {
        OmronAddressMap.ValidateRange(OmronMemoryArea.DM, start, 2);
        byte[] data = FloatConverter.ToBytes(value);

        _masterLock.Wait();
        try
        {
            Master.MemoryAreaWrite(OmronAddressMap.DM_WORD, (ushort)start, 0x00, 2, data);
        }
        finally { _masterLock.Release(); }
    }

    public void WriteDMFloatArray(int start, float[] values)
    {
        OmronAddressMap.ValidateRange(OmronMemoryArea.DM, start, values.Length * 2);
        ValidateWordCount(values.Length * 2);
        ushort[] words = FloatConverter.FromFloatArray(values);
        byte[] data = WordConverter.ToBigEndianBytes(words);

        _masterLock.Wait();
        try
        {
            Master.MemoryAreaWrite(OmronAddressMap.DM_WORD, (ushort)start, 0x00, (ushort)(values.Length * 2), data);
        }
        finally { _masterLock.Release(); }
    }

    // ═══════════════════════════════════════════════════════════════
    // CIO (Core I/O)
    // ═══════════════════════════════════════════════════════════════

    public bool[] ReadCIO(int start, int count)
    {
        return ReadBits(OmronMemoryArea.CIO, start, count);
    }

    public void WriteCIO(int start, bool[] values)
    {
        WriteBits(OmronMemoryArea.CIO, start, values);
    }

    public short[] ReadCIOWord(int start, int count)
    {
        return ReadWords(OmronMemoryArea.CIO, start, count);
    }

    public void WriteCIOWord(int start, short[] values)
    {
        WriteWords(OmronMemoryArea.CIO, start, values);
    }

    // ═══════════════════════════════════════════════════════════════
    // WR (Work Area)
    // ═══════════════════════════════════════════════════════════════

    public bool[] ReadWR(int start, int count)
    {
        return ReadBits(OmronMemoryArea.WR, start, count);
    }

    public void WriteWR(int start, bool[] values)
    {
        WriteBits(OmronMemoryArea.WR, start, values);
    }

    public short[] ReadWRWord(int start, int count)
    {
        return ReadWords(OmronMemoryArea.WR, start, count);
    }

    public void WriteWRWord(int start, short[] values)
    {
        WriteWords(OmronMemoryArea.WR, start, values);
    }

    // ═══════════════════════════════════════════════════════════════
    // HR (Holding Area)
    // ═══════════════════════════════════════════════════════════════

    public bool[] ReadHR(int start, int count)
    {
        return ReadBits(OmronMemoryArea.HR, start, count);
    }

    public void WriteHR(int start, bool[] values)
    {
        WriteBits(OmronMemoryArea.HR, start, values);
    }

    public short[] ReadHRWord(int start, int count)
    {
        return ReadWords(OmronMemoryArea.HR, start, count);
    }

    public void WriteHRWord(int start, short[] values)
    {
        WriteWords(OmronMemoryArea.HR, start, values);
    }

    // ═══════════════════════════════════════════════════════════════
    // AR (Auxiliary Area) — mostly read-only
    // ═══════════════════════════════════════════════════════════════

    public bool[] ReadAR(int start, int count)
    {
        return ReadBits(OmronMemoryArea.AR, start, count);
    }

    public short[] ReadARWord(int start, int count)
    {
        return ReadWords(OmronMemoryArea.AR, start, count);
    }

    // ═══════════════════════════════════════════════════════════════
    // TIM (Timer)
    // ═══════════════════════════════════════════════════════════════

    public short[] ReadTIM(int start, int count)
    {
        return ReadWords(OmronMemoryArea.TIM, start, count);
    }

    public void WriteTIM(int start, short[] values)
    {
        WriteWords(OmronMemoryArea.TIM, start, values);
    }

    public bool[] ReadTIMStatus(int start, int count)
    {
        return ReadBits(OmronMemoryArea.TIM, start, count);
    }

    // ═══════════════════════════════════════════════════════════════
    // CNT (Counter)
    // ═══════════════════════════════════════════════════════════════

    public short[] ReadCNT(int start, int count)
    {
        return ReadWords(OmronMemoryArea.CNT, start, count);
    }

    public void WriteCNT(int start, short[] values)
    {
        WriteWords(OmronMemoryArea.CNT, start, values);
    }

    public bool[] ReadCNTStatus(int start, int count)
    {
        return ReadBits(OmronMemoryArea.CNT, start, count);
    }

    // ═══════════════════════════════════════════════════════════════
    // EM (Extended Memory)
    // ═══════════════════════════════════════════════════════════════

    public short[] ReadEM(int bank, int start, int count)
    {
        OmronAddressMap.ValidateRange(OmronMemoryArea.EM, start, count);
        ValidateWordCount(count);

        byte areaCode = OmronAddressMap.GetWordAreaCode(OmronMemoryArea.EM, bank);

        _masterLock.Wait();
        try
        {
            byte[] raw = Master.MemoryAreaRead(areaCode, (ushort)start, 0x00, (ushort)count);
            return WordConverter.ToInt16ArrayFromBytes(raw);
        }
        finally { _masterLock.Release(); }
    }

    public void WriteEM(int bank, int start, short[] values)
    {
        OmronAddressMap.ValidateRange(OmronMemoryArea.EM, start, values.Length);
        ValidateWordCount(values.Length);

        byte areaCode = OmronAddressMap.GetWordAreaCode(OmronMemoryArea.EM, bank);
        byte[] data = WordConverter.ToBigEndianBytes(WordConverter.FromInt16Array(values));

        _masterLock.Wait();
        try
        {
            Master.MemoryAreaWrite(areaCode, (ushort)start, 0x00, (ushort)values.Length, data);
        }
        finally { _masterLock.Release(); }
    }

    // ═══════════════════════════════════════════════════════════════
    // BCD
    // ═══════════════════════════════════════════════════════════════

    public int ReadBCD(int dmRegister)
    {
        short[] raw = ReadDM(dmRegister, 1);
        return BcdConverter.ToInt(unchecked((ushort)raw[0]));
    }

    public void WriteBCD(int dmRegister, int value)
    {
        ushort bcd = BcdConverter.FromInt(value);
        WriteDM(dmRegister, new short[] { unchecked((short)bcd) });
    }

    // ═══════════════════════════════════════════════════════════════
    // STRING
    // ═══════════════════════════════════════════════════════════════

    public string ReadString(int dmStart, int wordCount)
    {
        short[] raw = ReadDM(dmStart, wordCount);
        ushort[] words = new ushort[raw.Length];
        for (int i = 0; i < raw.Length; i++)
            words[i] = unchecked((ushort)raw[i]);
        return StringConverter.ToString(words);
    }

    public void WriteString(int dmStart, string value, int maxWords)
    {
        ushort[] words = StringConverter.FromString(value, maxWords);
        short[] signed = new short[words.Length];
        for (int i = 0; i < words.Length; i++)
            signed[i] = unchecked((short)words[i]);
        WriteDM(dmStart, signed);
    }

    // ═══════════════════════════════════════════════════════════════
    // GENERIC API
    // ═══════════════════════════════════════════════════════════════

    public object Read(string address, int count = 1)
    {
        var (area, index, bitOffset, emBank) = OmronAddressMap.ParseAddress(address);
        bool isBitAddress = address.Contains('.', StringComparison.Ordinal);

        if (isBitAddress)
        {
            bool[] bits = ReadBits(area, index, count, emBank, bitOffset);
            return count == 1 ? bits[0] : bits;
        }

        short[] words = area switch
        {
            OmronMemoryArea.EM => ReadEM(emBank, index, count),
            _ => ReadWords(area, index, count)
        };

        return count == 1 ? words[0] : words;
    }

    public void Write(string address, object value)
    {
        var (area, index, bitOffset, emBank) = OmronAddressMap.ParseAddress(address);
        bool isBitAddress = address.Contains('.', StringComparison.Ordinal);

        if (isBitAddress && value is bool[] boolValues)
        {
            WriteBits(area, index, boolValues, emBank, bitOffset);
            return;
        }

        if (isBitAddress && value is bool boolValue)
        {
            WriteBits(area, index, new[] { boolValue }, emBank, bitOffset);
            return;
        }

        if (value is short[] shortValues)
        {
            if (area == OmronMemoryArea.EM)
                WriteEM(emBank, index, shortValues);
            else
                WriteWords(area, index, shortValues);
            return;
        }

        if (value is short shortVal)
        {
            if (area == OmronMemoryArea.EM)
                WriteEM(emBank, index, new[] { shortVal });
            else
                WriteWords(area, index, new[] { shortVal });
            return;
        }

        if (value is int intVal)
        {
            // DINT: only the DM double-word helpers exist today
            if (area != OmronMemoryArea.DM)
                throw new NotSupportedException($"32-bit values support DM area only: '{address}'.");
            WriteDMInt(index, intVal);
            return;
        }

        if (value is float floatVal)
        {
            // REAL: only the DM double-word helpers exist today
            if (area != OmronMemoryArea.DM)
                throw new NotSupportedException($"32-bit values support DM area only: '{address}'.");
            WriteDMFloat(index, floatVal);
            return;
        }

        if (value is bool singleBool)
        {
            // Dot-less address (e.g., "CIO100") targets bit 0 of the word.
            WriteBits(area, index, new[] { singleBool }, emBank);
            return;
        }

        throw new ArgumentException($"Unsupported value type: {value.GetType().Name}");
    }

    // ═══════════════════════════════════════════════════════════════
    // PRIVATE HELPERS
    // ═══════════════════════════════════════════════════════════════

    private short[] ReadWords(OmronMemoryArea area, int start, int count, int emBank = 0)
    {
        OmronAddressMap.ValidateRange(area, start, count);
        ValidateWordCount(count);

        byte areaCode = OmronAddressMap.GetWordAreaCode(area, emBank);
        ushort address = OmronAddressMap.GetWireAddress(area, start);

        _masterLock.Wait();
        try
        {
            byte[] raw = Master.MemoryAreaRead(areaCode, address, 0x00, (ushort)count);
            return WordConverter.ToInt16ArrayFromBytes(raw);
        }
        finally { _masterLock.Release(); }
    }

    private void WriteWords(OmronMemoryArea area, int start, short[] values, int emBank = 0)
    {
        OmronAddressMap.ValidateRange(area, start, values.Length);
        ValidateWordCount(values.Length);

        byte areaCode = OmronAddressMap.GetWordAreaCode(area, emBank);
        ushort address = OmronAddressMap.GetWireAddress(area, start);
        byte[] data = WordConverter.ToBigEndianBytes(WordConverter.FromInt16Array(values));

        _masterLock.Wait();
        try
        {
            Master.MemoryAreaWrite(areaCode, address, 0x00, (ushort)values.Length, data);
        }
        finally { _masterLock.Release(); }
    }

    /// <summary>
    /// Validate a bit access range. For TIM/CNT each flag is one item per number
    /// (start..start+count-1); for word-oriented areas the span may cross word
    /// boundaries: last touched word = start + (bitOffset + count - 1) / 16.
    /// </summary>
    private static void ValidateBitRange(OmronMemoryArea area, int start, int count, int bitOffset)
    {
        if (area is OmronMemoryArea.TIM or OmronMemoryArea.CNT)
        {
            OmronAddressMap.ValidateRange(area, start, count);
        }
        else
        {
            OmronAddressMap.ValidateAddress(area, start);
            OmronAddressMap.ValidateAddress(area, start + (bitOffset + count - 1) / 16);
        }
    }

    private bool[] ReadBits(OmronMemoryArea area, int start, int count, int emBank = 0, int bitOffset = 0)
    {
        ValidateBitRange(area, start, count, bitOffset);
        ValidateBitCount(count);

        byte areaCode = OmronAddressMap.GetBitAreaCode(area, emBank);
        ushort address = OmronAddressMap.GetWireAddress(area, start);

        _masterLock.Wait();
        try
        {
            byte[] raw = Master.MemoryAreaRead(areaCode, address, (byte)bitOffset, (ushort)count);
            // FINS bit read: each byte contains one bit value (0x00 or 0x01)
            bool[] result = new bool[raw.Length];
            for (int i = 0; i < raw.Length; i++)
                result[i] = raw[i] != 0x00;
            return result;
        }
        finally { _masterLock.Release(); }
    }

    private void WriteBits(OmronMemoryArea area, int start, bool[] values, int emBank = 0, int bitOffset = 0)
    {
        ValidateBitRange(area, start, values.Length, bitOffset);
        ValidateBitCount(values.Length);

        byte areaCode = OmronAddressMap.GetBitAreaCode(area, emBank);
        ushort address = OmronAddressMap.GetWireAddress(area, start);
        // FINS bit write: each byte contains one bit value (0x00 or 0x01)
        byte[] data = new byte[values.Length];
        for (int i = 0; i < values.Length; i++)
            data[i] = values[i] ? (byte)0x01 : (byte)0x00;

        _masterLock.Wait();
        try
        {
            Master.MemoryAreaWrite(areaCode, address, (byte)bitOffset, (ushort)values.Length, data);
        }
        finally { _masterLock.Release(); }
    }

    // ─── Validation ───

    private static void ValidateWordCount(int count)
    {
        if (count <= 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must be positive.");
        if (count > MAX_WORDS_PER_REQUEST)
            throw new ArgumentOutOfRangeException(nameof(count),
                $"Count {count} exceeds maximum of {MAX_WORDS_PER_REQUEST} words per FINS request.");
    }

    private static void ValidateBitCount(int count)
    {
        if (count <= 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must be positive.");
        if (count > MAX_BITS_PER_REQUEST)
            throw new ArgumentOutOfRangeException(nameof(count),
                $"Count {count} exceeds maximum of {MAX_BITS_PER_REQUEST} bits per FINS request.");
    }

    // ─── IDisposable ───

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_disposed) return;
        if (disposing)
        {
            lock (_reconnectLock)
            {
                _ctsReconnect?.Cancel();
                _ctsReconnect?.Dispose();
            }
            if (_master is IDisposable disposableMaster)
                disposableMaster.Dispose();
            _masterLock.Dispose();
        }
        _disposed = true;
    }
}
