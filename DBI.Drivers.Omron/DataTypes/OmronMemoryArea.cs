namespace DBI.Drivers.Omron.DataTypes;

/// <summary>
/// Omron PLC memory areas.
/// Each area has specific FINS area codes for bit and word access.
/// </summary>
public enum OmronMemoryArea
{
    /// <summary>CIO — Core I/O area (bit: 0x30, word: 0xB0). Range: 0–6143.</summary>
    CIO,

    /// <summary>WR — Work area (bit: 0x31, word: 0xB1). Range: 0–511.</summary>
    WR,

    /// <summary>HR — Holding area (bit: 0x32, word: 0xB2). Range: 0–511.</summary>
    HR,

    /// <summary>AR — Auxiliary area (bit: 0x33, word: 0xB3). Range: 0–959.</summary>
    AR,

    /// <summary>DM — Data Memory (bit: 0x02, word: 0x82). Range: 0–32767.</summary>
    DM,

    /// <summary>EM — Extended Memory (bit: 0x20, word: 0xA0). Range: 0–32767 per bank.</summary>
    EM,

    /// <summary>TIM — Timer (PV word: 0x89, status bit: 0x09). Range: 0–4095.</summary>
    TIM,

    /// <summary>CNT — Counter (PV word: 0x89, status bit: 0x09). Range: 0–4095.</summary>
    CNT
}
