namespace DBI.Drivers.Omron.TCP;

/// <summary>
/// FINS/TCP header model (16 bytes).
/// Wraps the FINS command frame when sent over TCP.
/// </summary>
public class FinsTcpHeader
{
    /// <summary>"FINS" magic bytes: 0x46, 0x49, 0x4E, 0x53</summary>
    public static readonly byte[] FINS_MAGIC = { 0x46, 0x49, 0x4E, 0x53 };

    /// <summary>TCP command: Node Address Data Send (client → PLC)</summary>
    public const uint CMD_NODE_ADDRESS_SEND = 0x00000000;

    /// <summary>TCP command: Node Address Data Receive (PLC → client)</summary>
    public const uint CMD_NODE_ADDRESS_RECV = 0x00000001;

    /// <summary>TCP command: FINS Frame Send</summary>
    public const uint CMD_FINS_FRAME = 0x00000002;

    /// <summary>Length of payload after the length field (bytes 8–end).</summary>
    public uint Length { get; set; }

    /// <summary>TCP command code.</summary>
    public uint Command { get; set; }

    /// <summary>Error code (0 = no error).</summary>
    public uint ErrorCode { get; set; }

    /// <summary>
    /// Serialize header to 16-byte array.
    /// Format: FINS(4) + Length(4) + Command(4) + ErrorCode(4)
    /// All fields are big-endian.
    /// </summary>
    public byte[] ToBytes()
    {
        byte[] header = new byte[16];

        // FINS magic
        Array.Copy(FINS_MAGIC, 0, header, 0, 4);

        // Length (big-endian)
        header[4] = (byte)((Length >> 24) & 0xFF);
        header[5] = (byte)((Length >> 16) & 0xFF);
        header[6] = (byte)((Length >> 8) & 0xFF);
        header[7] = (byte)(Length & 0xFF);

        // Command (big-endian)
        header[8] = (byte)((Command >> 24) & 0xFF);
        header[9] = (byte)((Command >> 16) & 0xFF);
        header[10] = (byte)((Command >> 8) & 0xFF);
        header[11] = (byte)(Command & 0xFF);

        // Error code (big-endian)
        header[12] = (byte)((ErrorCode >> 24) & 0xFF);
        header[13] = (byte)((ErrorCode >> 16) & 0xFF);
        header[14] = (byte)((ErrorCode >> 8) & 0xFF);
        header[15] = (byte)(ErrorCode & 0xFF);

        return header;
    }

    /// <summary>
    /// Parse 16-byte array into FinsTcpHeader.
    /// </summary>
    public static FinsTcpHeader FromBytes(byte[] data)
    {
        if (data.Length < 16)
            throw new ArgumentException("FINS/TCP header requires at least 16 bytes.");

        // Verify magic
        if (data[0] != 0x46 || data[1] != 0x49 || data[2] != 0x4E || data[3] != 0x53)
            throw new ArgumentException("Invalid FINS/TCP header: missing 'FINS' magic bytes.");

        return new FinsTcpHeader
        {
            Length = (uint)((data[4] << 24) | (data[5] << 16) | (data[6] << 8) | data[7]),
            Command = (uint)((data[8] << 24) | (data[9] << 16) | (data[10] << 8) | data[11]),
            ErrorCode = (uint)((data[12] << 24) | (data[13] << 16) | (data[14] << 8) | data[15])
        };
    }
}
