namespace DBI.Drivers.Omron.Interfaces;

/// <summary>
/// Public interface for Omron PLC FINS communication.
/// Provides typed read/write methods for all memory areas.
/// Mirrors IDeltaClient from DBI.Drivers.Delta.PLC.
/// </summary>
public interface IOmronClient : IDisposable
{
    // ─── Connection Management ───

    /// <summary>Connect to PLC via FINS/TCP.</summary>
    void Connect();

    /// <summary>Disconnect from PLC.</summary>
    void Disconnect();

    /// <summary>Current connection state.</summary>
    bool IsConnected { get; }

    /// <summary>Enable auto-reconnect on connection loss.</summary>
    bool AutoReconnect { get; set; }

    /// <summary>Interval between reconnect attempts in milliseconds.</summary>
    int ReconnectInterval { get; set; }

    /// <summary>Maximum retry count (-1 = infinite).</summary>
    int MaxRetry { get; set; }

    // ─── DM (Data Memory) — Word Access ───

    /// <summary>Read DM word registers as Int16 array.</summary>
    short[] ReadDM(int start, int count);

    /// <summary>Write Int16 values to DM word registers.</summary>
    void WriteDM(int start, short[] values);

    /// <summary>Read single DINT (32-bit) from DM (consumes 2 words).</summary>
    int ReadDMInt(int start);

    /// <summary>Read DINT array from DM.</summary>
    int[] ReadDMIntArray(int start, int count);

    /// <summary>Write single DINT to DM.</summary>
    void WriteDMInt(int start, int value);

    /// <summary>Write DINT array to DM.</summary>
    void WriteDMIntArray(int start, int[] values);

    /// <summary>Read single REAL (float) from DM (consumes 2 words).</summary>
    float ReadDMFloat(int start);

    /// <summary>Read REAL array from DM.</summary>
    float[] ReadDMFloatArray(int start, int count);

    /// <summary>Write single REAL to DM.</summary>
    void WriteDMFloat(int start, float value);

    /// <summary>Write REAL array to DM.</summary>
    void WriteDMFloatArray(int start, float[] values);

    // ─── CIO (Core I/O) ───

    /// <summary>Read CIO bits.</summary>
    bool[] ReadCIO(int start, int count);

    /// <summary>Write CIO bits.</summary>
    void WriteCIO(int start, bool[] values);

    /// <summary>Read CIO word registers.</summary>
    short[] ReadCIOWord(int start, int count);

    /// <summary>Write CIO word registers.</summary>
    void WriteCIOWord(int start, short[] values);

    // ─── WR (Work Area) ───

    /// <summary>Read WR bits.</summary>
    bool[] ReadWR(int start, int count);

    /// <summary>Write WR bits.</summary>
    void WriteWR(int start, bool[] values);

    /// <summary>Read WR word registers.</summary>
    short[] ReadWRWord(int start, int count);

    /// <summary>Write WR word registers.</summary>
    void WriteWRWord(int start, short[] values);

    // ─── HR (Holding Area) ───

    /// <summary>Read HR bits.</summary>
    bool[] ReadHR(int start, int count);

    /// <summary>Write HR bits.</summary>
    void WriteHR(int start, bool[] values);

    /// <summary>Read HR word registers.</summary>
    short[] ReadHRWord(int start, int count);

    /// <summary>Write HR word registers.</summary>
    void WriteHRWord(int start, short[] values);

    // ─── AR (Auxiliary Area) ───

    /// <summary>Read AR bits (mostly read-only).</summary>
    bool[] ReadAR(int start, int count);

    /// <summary>Read AR word registers (mostly read-only).</summary>
    short[] ReadARWord(int start, int count);

    // ─── TIM (Timer) ───

    /// <summary>Read timer present values (PV).</summary>
    short[] ReadTIM(int start, int count);

    /// <summary>Write timer present values.</summary>
    void WriteTIM(int start, short[] values);

    /// <summary>Read timer completion flags.</summary>
    bool[] ReadTIMStatus(int start, int count);

    // ─── CNT (Counter) ───

    /// <summary>Read counter present values (PV).</summary>
    short[] ReadCNT(int start, int count);

    /// <summary>Write counter present values.</summary>
    void WriteCNT(int start, short[] values);

    /// <summary>Read counter completion flags.</summary>
    bool[] ReadCNTStatus(int start, int count);

    // ─── EM (Extended Memory) ───

    /// <summary>Read EM word registers from specified bank.</summary>
    short[] ReadEM(int bank, int start, int count);

    /// <summary>Write EM word registers to specified bank.</summary>
    void WriteEM(int bank, int start, short[] values);

    // ─── BCD ───

    /// <summary>Read single BCD value from DM register.</summary>
    int ReadBCD(int dmRegister);

    /// <summary>Write single BCD value to DM register.</summary>
    void WriteBCD(int dmRegister, int value);

    // ─── String ───

    /// <summary>Read ASCII string from DM registers (2 chars per word).</summary>
    string ReadString(int dmStart, int wordCount);

    /// <summary>Write ASCII string to DM registers.</summary>
    void WriteString(int dmStart, string value, int maxWords);

    // ─── Generic API ───

    /// <summary>
    /// Read value(s) by string address.
    /// Supported formats: "DM100", "CIO0", "WR50", "HR200", "TIM10", "CNT5", "EM0:100"
    /// </summary>
    object Read(string address, int count = 1);

    /// <summary>
    /// Write value by string address.
    /// </summary>
    void Write(string address, object value);
}
