using DBI.Drivers.Omron.DataTypes;

namespace DBI.Drivers.Omron;

/// <summary>
/// Static mapping between Omron PLC memory areas and FINS area codes.
/// Includes address validation and string address parsing.
/// Mirrors DeltaAddressMap from DBI.Drivers.Delta.PLC.
/// </summary>
public static class OmronAddressMap
{
    // ─── FINS Area Codes (Word Access) ───
    public const byte CIO_WORD = 0xB0;
    public const byte WR_WORD = 0xB1;
    public const byte HR_WORD = 0xB2;
    public const byte AR_WORD = 0xB3;
    public const byte DM_WORD = 0x82;
    public const byte EM_WORD = 0xA0;   // Bank 0. Bank N = 0xA0 + N
    public const byte TIM_PV = 0x89;
    public const byte CNT_PV = 0x89;

    // ─── FINS Area Codes (Bit Access) ───
    public const byte CIO_BIT = 0x30;
    public const byte WR_BIT = 0x31;
    public const byte HR_BIT = 0x32;
    public const byte AR_BIT = 0x33;
    public const byte DM_BIT = 0x02;
    public const byte EM_BIT = 0x20;    // Bank 0. Bank N = 0x20 + N
    public const byte TIM_STATUS = 0x09;
    public const byte CNT_STATUS = 0x09;

    /// <summary>
    /// TIM and CNT share the same FINS area codes (0x89 PV, 0x09 flag).
    /// Counters are distinguished by a 0x8000 address offset (W342 §5-2-2):
    /// TIM = 0x0000–0x0FFF, CNT = 0x8000–0x8FFF.
    /// </summary>
    public const int CNT_ADDRESS_OFFSET = 0x8000;

    /// <summary>
    /// Maximum EM bank index (EM_0–EM_12). FINS word area codes 0xA0–0xAC and
    /// bit area codes 0x20–0x2C cover exactly these banks; 0xAD+ aliases HR/other
    /// areas, so larger banks must be rejected. (CJ2 extended bank codes 0x50–0x5F
    /// are not implemented by this mapping.)
    /// </summary>
    public const int MAX_EM_BANK = 0x0C;

    // ─── Address Ranges (CS/CJ series defaults — largest ranges) ───
    private static readonly Dictionary<OmronMemoryArea, (int min, int max)> _ranges = new()
    {
        { OmronMemoryArea.CIO, (0, 6143) },
        { OmronMemoryArea.WR,  (0, 511) },
        { OmronMemoryArea.HR,  (0, 511) },
        { OmronMemoryArea.AR,  (0, 959) },
        { OmronMemoryArea.DM,  (0, 32767) },
        { OmronMemoryArea.EM,  (0, 32767) },
        { OmronMemoryArea.TIM, (0, 4095) },
        { OmronMemoryArea.CNT, (0, 4095) },
    };

    /// <summary>
    /// Get FINS area code for word access.
    /// </summary>
    public static byte GetWordAreaCode(OmronMemoryArea area, int emBank = 0)
    {
        return area switch
        {
            OmronMemoryArea.CIO => CIO_WORD,
            OmronMemoryArea.WR  => WR_WORD,
            OmronMemoryArea.HR  => HR_WORD,
            OmronMemoryArea.AR  => AR_WORD,
            OmronMemoryArea.DM  => DM_WORD,
            OmronMemoryArea.EM  => GetEmAreaCode(EM_WORD, emBank),
            OmronMemoryArea.TIM => TIM_PV,
            OmronMemoryArea.CNT => CNT_PV,
            _ => throw new NotSupportedException($"Unsupported memory area: {area}")
        };
    }

    /// <summary>
    /// Get FINS area code for bit access.
    /// </summary>
    public static byte GetBitAreaCode(OmronMemoryArea area, int emBank = 0)
    {
        return area switch
        {
            OmronMemoryArea.CIO => CIO_BIT,
            OmronMemoryArea.WR  => WR_BIT,
            OmronMemoryArea.HR  => HR_BIT,
            OmronMemoryArea.AR  => AR_BIT,
            OmronMemoryArea.DM  => DM_BIT,
            OmronMemoryArea.EM  => GetEmAreaCode(EM_BIT, emBank),
            OmronMemoryArea.TIM => TIM_STATUS,
            OmronMemoryArea.CNT => CNT_STATUS,
            _ => throw new NotSupportedException($"Unsupported memory area for bit access: {area}")
        };
    }

    private static byte GetEmAreaCode(byte baseCode, int emBank)
    {
        if (emBank < 0 || emBank > MAX_EM_BANK)
            throw new ArgumentOutOfRangeException(nameof(emBank), emBank,
                $"EM bank must be in range [0–{MAX_EM_BANK}]");
        return (byte)(baseCode + emBank);
    }

    /// <summary>
    /// Convert a logical index to the FINS wire address.
    /// Only CNT needs translation (+0x8000) since it shares area codes with TIM.
    /// </summary>
    public static ushort GetWireAddress(OmronMemoryArea area, int index)
        => (ushort)(area == OmronMemoryArea.CNT ? index + CNT_ADDRESS_OFFSET : index);

    /// <summary>
    /// Validate that an address is within the valid range for a memory area.
    /// </summary>
    public static void ValidateAddress(OmronMemoryArea area, int index)
    {
        if (!_ranges.TryGetValue(area, out var range))
            throw new NotSupportedException($"Unsupported memory area: {area}");

        if (index < range.min || index > range.max)
            throw new ArgumentOutOfRangeException(nameof(index),
                $"{area} address {index} out of range [{range.min}–{range.max}]");
    }

    /// <summary>
    /// Validate that both the start address and the last element of a
    /// multi-element access stay within the valid range for a memory area.
    /// </summary>
    public static void ValidateRange(OmronMemoryArea area, int start, int count)
    {
        ValidateAddress(area, start);
        if (count > 1)
            ValidateAddress(area, start + count - 1);
    }

    /// <summary>
    /// Parse a string address into memory area, index, and bit offset.
    /// Supported formats:
    ///   "DM100"    → (DM, 100, 0)
    ///   "CIO0.5"   → (CIO, 0, 5)
    ///   "WR50"     → (WR, 50, 0)
    ///   "HR200"    → (HR, 200, 0)
    ///   "AR100"    → (AR, 100, 0)
    ///   "TIM10"    → (TIM, 10, 0)
    ///   "CNT5"     → (CNT, 5, 0)
    ///   "EM0:100"  → (EM, 100, 0) with bank 0
    /// </summary>
    public static (OmronMemoryArea area, int index, int bitOffset, int emBank) ParseAddress(string address)
    {
        if (string.IsNullOrWhiteSpace(address))
            throw new ArgumentException("Address cannot be null or empty.", nameof(address));

        address = address.Trim().ToUpperInvariant();

        // Extract area prefix (letters)
        int i = 0;
        while (i < address.Length && char.IsLetter(address[i]))
            i++;

        if (i == 0)
            throw new ArgumentException($"Invalid address format: '{address}'. Must start with area prefix (DM, CIO, WR, HR, AR, TIM, CNT, EM).");

        string areaStr = address[..i];
        string remainder = address[i..];

        // Parse area
        OmronMemoryArea area = areaStr switch
        {
            "DM"  => OmronMemoryArea.DM,
            "CIO" => OmronMemoryArea.CIO,
            "WR"  => OmronMemoryArea.WR,
            "W"   => OmronMemoryArea.WR,
            "HR"  => OmronMemoryArea.HR,
            "H"   => OmronMemoryArea.HR,
            "AR"  => OmronMemoryArea.AR,
            "A"   => OmronMemoryArea.AR,
            "TIM" => OmronMemoryArea.TIM,
            "T"   => OmronMemoryArea.TIM,
            "CNT" => OmronMemoryArea.CNT,
            "C"   => OmronMemoryArea.CNT,
            "EM"  => OmronMemoryArea.EM,
            "E"   => OmronMemoryArea.EM,
            _ => throw new ArgumentException($"Unknown memory area: '{areaStr}'")
        };

        int emBank = 0;
        int index2;
        int bitOffset = 0;

        // Handle EM bank: "EM0:100" or "E0:100"
        if (area == OmronMemoryArea.EM && remainder.Contains(':'))
        {
            var parts = remainder.Split(':');
            if (parts.Length != 2)
                throw new ArgumentException($"Invalid EM address format: '{address}'. Expected 'EM<bank>:<address>'.");

            emBank = int.Parse(parts[0]);
            if (emBank < 0 || emBank > MAX_EM_BANK)
                throw new ArgumentOutOfRangeException(nameof(emBank),
                    $"EM bank {emBank} out of range [0–{MAX_EM_BANK}]");
            string addrPart = parts[1];

            // Check for bit offset: "100.5"
            if (addrPart.Contains('.'))
            {
                var dotParts = addrPart.Split('.');
                index2 = int.Parse(dotParts[0]);
                bitOffset = int.Parse(dotParts[1]);
            }
            else
            {
                index2 = int.Parse(addrPart);
            }
        }
        // Handle bit offset: "CIO0.5"
        else if (remainder.Contains('.'))
        {
            var parts = remainder.Split('.');
            index2 = int.Parse(parts[0]);
            bitOffset = int.Parse(parts[1]);
        }
        else
        {
            index2 = int.Parse(remainder);
        }

        ValidateAddress(area, index2);

        if (bitOffset < 0 || bitOffset > 15)
            throw new ArgumentOutOfRangeException(nameof(bitOffset),
                $"Bit offset {bitOffset} out of range [0–15]");

        return (area, index2, bitOffset, emBank);
    }

    /// <summary>
    /// Get the FINS area code for a string address (word access).
    /// </summary>
    public static byte GetAreaCode(string areaName, bool isBit = false, int emBank = 0)
    {
        var area = areaName.ToUpperInvariant() switch
        {
            "DM"  => OmronMemoryArea.DM,
            "CIO" => OmronMemoryArea.CIO,
            "WR" or "W" => OmronMemoryArea.WR,
            "HR" or "H" => OmronMemoryArea.HR,
            "AR" or "A" => OmronMemoryArea.AR,
            "TIM" or "T" => OmronMemoryArea.TIM,
            "CNT" or "C" => OmronMemoryArea.CNT,
            "EM" or "E" => OmronMemoryArea.EM,
            _ => throw new ArgumentException($"Unknown memory area: '{areaName}'")
        };

        return isBit ? GetBitAreaCode(area, emBank) : GetWordAreaCode(area, emBank);
    }
}
