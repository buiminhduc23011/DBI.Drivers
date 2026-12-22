using System;

namespace DBI.Drivers.Delta.PLC
{
    /// <summary>
    /// Ánh xạ từ vùng nhớ PLC Delta sang địa chỉ Modbus register/coil.
    /// Hỗ trợ DVP series (TCP và RTU/ASCII), AS series (TCP).
    /// Có range validation theo datasheet Delta.
    /// </summary>
    public static class DeltaAddressMap
    {
        // ======================= D Register (Word) =======================

        /// <summary>
        /// DVP: D0–D4999 → 0x1000–0x238F
        /// AS:  D0–D29999 → 0x0000–0x752F
        /// RTU/ASCII: dùng cùng mapping với DVP.
        /// </summary>
        public static ushort GetDAddress(int index, DeltaConnectionType type = DeltaConnectionType.TcpDVP)
        {
            if (type == DeltaConnectionType.TcpAS)
            {
                if (index < 0 || index > 29999)
                    throw new ArgumentOutOfRangeException(nameof(index), index,
                        "AS Series D register range: D0–D29999");
                return (ushort)(0x0000 + index);
            }

            // DVP series (TCP, RTU, ASCII đều dùng chung mapping)
            if (index < 0 || index > 4999)
                throw new ArgumentOutOfRangeException(nameof(index), index,
                    "DVP Series D register range: D0–D4999");
            return (ushort)(0x1000 + index);
        }

        // ======================= M Bit =======================

        /// <summary>
        /// DVP: M0–M1535 → 0x0800–0x0DFF, M1536–M4095 → 0xB000–0xB9FF
        /// (DVP M relays are split over two Modbus coil blocks.)
        /// AS:  M0–M8191 → 0x0000–0x1FFF
        /// RTU/ASCII: dùng cùng mapping với DVP.
        /// </summary>
        public static ushort GetMAddress(int index, DeltaConnectionType type = DeltaConnectionType.TcpDVP)
        {
            if (type == DeltaConnectionType.TcpAS)
            {
                if (index < 0 || index > 8191)
                    throw new ArgumentOutOfRangeException(nameof(index), index,
                        "AS Series M bit range: M0–M8191");
                return (ushort)(0x0000 + index);
            }

            if (index < 0 || index > 4095)
                throw new ArgumentOutOfRangeException(nameof(index), index,
                    "DVP Series M bit range: M0–M4095");

            // M1536+ lives in a separate coil block (0xB000), not the C block (0x0E00).
            return index < 1536
                ? (ushort)(0x0800 + index)
                : (ushort)(0xB000 + (index - 1536));
        }

        // ======================= X Bit =======================

        /// <summary>
        /// DVP: X0–X377 (octal) → 0x0400–0x40FF (tối đa 256 điểm)
        /// AS:  X0–X1023 → 0x6000–0x63FF
        /// RTU/ASCII: dùng cùng mapping với DVP.
        /// </summary>
        public static ushort GetXAddress(int index, DeltaConnectionType type = DeltaConnectionType.TcpDVP)
        {
            if (type == DeltaConnectionType.TcpAS)
            {
                if (index < 0 || index > 1023)
                    throw new ArgumentOutOfRangeException(nameof(index), index,
                        "AS Series X bit range: X0–X1023");
                return (ushort)(0x6000 + index);
            }

            if (index < 0 || index > 255)
                throw new ArgumentOutOfRangeException(nameof(index), index,
                    "DVP Series X bit range: X0–X377 (octal, max 255 decimal)");
            return (ushort)(0x0400 + index);
        }

        // ======================= Y Bit =======================

        /// <summary>
        /// DVP: Y0–Y377 (octal) → 0x0500–0x50FF
        /// AS:  Y0–Y1023 → 0xA000–0xA3FF
        /// RTU/ASCII: dùng cùng mapping với DVP.
        /// </summary>
        public static ushort GetYAddress(int index, DeltaConnectionType type = DeltaConnectionType.TcpDVP)
        {
            if (type == DeltaConnectionType.TcpAS)
            {
                if (index < 0 || index > 1023)
                    throw new ArgumentOutOfRangeException(nameof(index), index,
                        "AS Series Y bit range: Y0–Y1023");
                return (ushort)(0xA000 + index);
            }

            if (index < 0 || index > 255)
                throw new ArgumentOutOfRangeException(nameof(index), index,
                    "DVP Series Y bit range: Y0–Y377 (octal, max 255 decimal)");
            return (ushort)(0x0500 + index);
        }

        // ======================= S Bit =======================

        /// <summary>
        /// DVP: S0–S999 → 0x0000–0x03E7
        /// AS:  S0–S1023 → 0x5000–0x53FF
        /// RTU/ASCII: dùng cùng mapping với DVP.
        /// </summary>
        public static ushort GetSAddress(int index, DeltaConnectionType type = DeltaConnectionType.TcpDVP)
        {
            if (type == DeltaConnectionType.TcpAS)
            {
                if (index < 0 || index > 1023)
                    throw new ArgumentOutOfRangeException(nameof(index), index,
                        "AS Series S bit range: S0–S1023");
                return (ushort)(0x5000 + index);
            }

            if (index < 0 || index > 999)
                throw new ArgumentOutOfRangeException(nameof(index), index,
                    "DVP Series S bit range: S0–S999");
            return (ushort)(0x0000 + index);
        }

        // ======================= T (Timer) =======================

        /// <summary>
        /// DVP: T0–T255 → 0x0600–0x06FF
        /// AS:  T0–T2047 → 0xE000–0xE7FF
        /// RTU/ASCII: dùng cùng mapping với DVP.
        /// </summary>
        public static ushort GetTAddress(int index, DeltaConnectionType type = DeltaConnectionType.TcpDVP)
        {
            if (type == DeltaConnectionType.TcpAS)
            {
                if (index < 0 || index > 2047)
                    throw new ArgumentOutOfRangeException(nameof(index), index,
                        "AS Series T range: T0–T2047");
                return (ushort)(0xE000 + index);
            }

            if (index < 0 || index > 255)
                throw new ArgumentOutOfRangeException(nameof(index), index,
                    "DVP Series T range: T0–T255");
            return (ushort)(0x0600 + index);
        }

        // ======================= C (Counter) =======================

        /// <summary>
        /// DVP: C0–C255 → 0x0E00–0x0EFF
        /// AS:  C0–C1023 → 0xF000–0xF3FF
        /// RTU/ASCII: dùng cùng mapping với DVP.
        /// </summary>
        public static ushort GetCAddress(int index, DeltaConnectionType type = DeltaConnectionType.TcpDVP)
        {
            if (type == DeltaConnectionType.TcpAS)
            {
                if (index < 0 || index > 1023)
                    throw new ArgumentOutOfRangeException(nameof(index), index,
                        "AS Series C range: C0–C1023");
                return (ushort)(0xF000 + index);
            }

            if (index < 0 || index > 255)
                throw new ArgumentOutOfRangeException(nameof(index), index,
                    "DVP Series C range: C0–C255");
            return (ushort)(0x0E00 + index);
        }

        // ======================= SR (Special Register — AS only) =======================

        /// <summary>AS Series only: SR0–SR511 → 0xC000–0xC1FF</summary>
        public static ushort GetSRAddress(int index)
        {
            if (index < 0 || index > 511)
                throw new ArgumentOutOfRangeException(nameof(index), index,
                    "AS Series SR range: SR0–SR511");
            return (ushort)(0xC000 + index);
        }

        // ======================= HC (High-Speed Counter — AS only) =======================

        /// <summary>AS Series only: HC0–HC255 → 0xFC00–0xFCFF</summary>
        public static ushort GetHCAddress(int index)
        {
            if (index < 0 || index > 255)
                throw new ArgumentOutOfRangeException(nameof(index), index,
                    "AS Series HC range: HC0–HC255");
            return (ushort)(0xFC00 + index);
        }

        // ======================= E (Expansion Register — AS only) =======================

        /// <summary>AS Series only: E0–E255 → 0xFE00–0xFEFF</summary>
        public static ushort GetEAddress(int index)
        {
            if (index < 0 || index > 255)
                throw new ArgumentOutOfRangeException(nameof(index), index,
                    "AS Series E range: E0–E255");
            return (ushort)(0xFE00 + index);
        }

        // ======================= Generic =======================

        public static ushort GetAddress(string area, int index, DeltaConnectionType type = DeltaConnectionType.TcpDVP)
        {
            switch (area.ToUpper())
            {
                case "D":  return GetDAddress(index, type);
                case "M":  return GetMAddress(index, type);
                case "X":  return GetXAddress(index, type);
                case "Y":  return GetYAddress(index, type);
                case "S":  return GetSAddress(index, type);
                case "T":  return GetTAddress(index, type);
                case "C":  return GetCAddress(index, type);
                case "SR": return GetSRAddress(index);
                case "HC": return GetHCAddress(index);
                case "E":  return GetEAddress(index);
                default:   throw new ArgumentException($"Unknown area: {area}");
            }
        }
    }
}
