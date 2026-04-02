namespace DBI.Drivers.Omron.DataTypes;

/// <summary>
/// Omron PLC tag metadata model.
/// Mirrors PlcTag from DBI.Drivers.Delta.PLC.
/// </summary>
public class OmronTag
{
    /// <summary>Tag display name (e.g., "MotorSpeed").</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Memory area (DM, CIO, WR, HR, AR, EM, TIM, CNT).</summary>
    public OmronMemoryArea MemoryArea { get; set; }

    /// <summary>Starting address within the memory area (e.g., 100 for DM100).</summary>
    public int Address { get; set; }

    /// <summary>Bit offset within the word (0–15, used for bit access).</summary>
    public int BitOffset { get; set; }

    /// <summary>Runtime data type (short, int, float, bool, string).</summary>
    public Type DataType { get; set; } = typeof(short);

    /// <summary>Current value.</summary>
    public object? Value { get; set; }
}
