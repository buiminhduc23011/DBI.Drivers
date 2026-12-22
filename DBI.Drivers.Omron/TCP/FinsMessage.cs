using DBI.Drivers.Omron.Exceptions;

namespace DBI.Drivers.Omron.TCP;

/// <summary>
/// FINS frame builder and parser.
/// Constructs FINS/TCP frames for memory area read/write commands
/// and parses PLC responses.
/// </summary>
public static class FinsMessage
{
    // ─── FINS Command Codes ───
    public const byte CMD_MEMORY_AREA_READ_HI = 0x01;
    public const byte CMD_MEMORY_AREA_READ_LO = 0x01;
    public const byte CMD_MEMORY_AREA_WRITE_HI = 0x01;
    public const byte CMD_MEMORY_AREA_WRITE_LO = 0x02;

    // ─── FINS Header Constants ───
    public const byte ICF_COMMAND = 0x80;     // Command frame
    public const byte ICF_RESPONSE = 0xC0;    // Response frame
    public const byte RSV = 0x00;             // Reserved
    public const byte GCT = 0x02;             // Gateway count
    public const byte DNA_LOCAL = 0x00;       // Local network
    public const byte UNIT_CPU = 0x00;        // CPU unit

    // ─── FINS Header Size ───
    public const int FINS_HEADER_SIZE = 10;
    public const int TCP_HEADER_SIZE = 16;

    /// <summary>Offset of the SID byte inside the FINS header.</summary>
    public const int FINS_SID_OFFSET = 9;

    private static int _sid;

    /// <summary>
    /// Get next Service ID (0x00-0xFF, auto-incrementing, wraps around).
    /// Thread-safe.
    /// </summary>
    public static byte NextSid() => (byte)(Interlocked.Increment(ref _sid) & 0xFF);

    /// <summary>
    /// Reset SID counter (for testing).
    /// </summary>
    public static void ResetSid() => _sid = 0;

    /// <summary>
    /// Build FINS/TCP node address negotiation request (20 bytes).
    /// Sent immediately after TCP connect.
    /// </summary>
    /// <param name="clientNode">Client node address (0 = auto-assign).</param>
    public static byte[] BuildNodeAddressRequest(byte clientNode = 0)
    {
        byte[] frame = new byte[20];

        // FINS/TCP header
        var header = new FinsTcpHeader
        {
            Length = 12,    // 12 bytes after length field
            Command = FinsTcpHeader.CMD_NODE_ADDRESS_SEND,
            ErrorCode = 0
        };
        Array.Copy(header.ToBytes(), 0, frame, 0, 16);

        // Client node (4 bytes, big-endian, last byte is node)
        frame[16] = 0x00;
        frame[17] = 0x00;
        frame[18] = 0x00;
        frame[19] = clientNode;

        return frame;
    }

    /// <summary>
    /// Parse node address negotiation response (24 bytes).
    /// </summary>
    /// <returns>Tuple of (serverNode, clientNode).</returns>
    public static (byte serverNode, byte clientNode) ParseNodeAddressResponse(byte[] response)
    {
        if (response.Length < 24)
            throw new ArgumentException($"Node address response too short: expected 24 bytes, got {response.Length}");

        var header = FinsTcpHeader.FromBytes(response);

        if (header.Command != FinsTcpHeader.CMD_NODE_ADDRESS_RECV)
            throw new ArgumentException($"Unexpected command in node address response: 0x{header.Command:X8}");

        if (header.ErrorCode != 0)
            throw new InvalidOperationException($"Node address negotiation failed with error: 0x{header.ErrorCode:X8}");

        byte serverNode = response[23]; // Last byte of server node field
        byte clientNode = response[19]; // Last byte of client node field

        // W421 §7-4-2. The response uses two 32-bit fields, both in 1..254.
        if (header.Length != 16 || response.Length != 24 ||
            response[16] != 0 || response[17] != 0 || response[18] != 0 ||
            response[20] != 0 || response[21] != 0 || response[22] != 0 ||
            serverNode is 0 or 255 || clientNode is 0 or 255 || serverNode == clientNode)
            throw new ArgumentException("Invalid FINS/TCP negotiation length or node address.");

        return (serverNode, clientNode);
    }

    /// <summary>
    /// Build FINS header (10 bytes) for a command.
    /// </summary>
    public static byte[] BuildFinsHeader(byte destNode, byte srcNode, byte sid)
    {
        return new byte[]
        {
            ICF_COMMAND,    // ICF: Command
            RSV,            // RSV: Reserved
            GCT,            // GCT: Gateway count
            DNA_LOCAL,      // DNA: Destination network (local)
            destNode,       // DA1: Destination node
            UNIT_CPU,       // DA2: Destination unit (CPU)
            DNA_LOCAL,      // SNA: Source network (local)
            srcNode,        // SA1: Source node
            UNIT_CPU,       // SA2: Source unit
            sid             // SID: Service ID
        };
    }

    /// <summary>
    /// Build Memory Area Read command frame (FINS/TCP).
    /// Command code: 0x0101
    /// </summary>
    public static byte[] BuildMemoryAreaRead(
        byte destNode, byte srcNode,
        byte areaCode, ushort address, byte bitOffset, ushort count)
    {
        byte sid = NextSid();

        // FINS header (10) + command (2) + area (1) + address (2) + bit (1) + count (2) = 18 bytes
        byte[] finsPayload = new byte[FINS_HEADER_SIZE + 8];

        // FINS header
        byte[] finsHeader = BuildFinsHeader(destNode, srcNode, sid);
        Array.Copy(finsHeader, 0, finsPayload, 0, FINS_HEADER_SIZE);

        // Command: Memory Area Read (01 01)
        finsPayload[10] = CMD_MEMORY_AREA_READ_HI;
        finsPayload[11] = CMD_MEMORY_AREA_READ_LO;

        // Memory area code
        finsPayload[12] = areaCode;

        // Address (big-endian)
        finsPayload[13] = (byte)((address >> 8) & 0xFF);
        finsPayload[14] = (byte)(address & 0xFF);

        // Bit offset
        finsPayload[15] = bitOffset;

        // Count (big-endian)
        finsPayload[16] = (byte)((count >> 8) & 0xFF);
        finsPayload[17] = (byte)(count & 0xFF);

        // Wrap in FINS/TCP header
        return WrapInTcpFrame(finsPayload);
    }

    /// <summary>
    /// Build Memory Area Write command frame (FINS/TCP).
    /// Command code: 0x0102
    /// </summary>
    public static byte[] BuildMemoryAreaWrite(
        byte destNode, byte srcNode,
        byte areaCode, ushort address, byte bitOffset, ushort count, byte[] data)
    {
        byte sid = NextSid();

        // FINS header (10) + command (2) + area (1) + address (2) + bit (1) + count (2) + data
        byte[] finsPayload = new byte[FINS_HEADER_SIZE + 8 + data.Length];

        // FINS header
        byte[] finsHeader = BuildFinsHeader(destNode, srcNode, sid);
        Array.Copy(finsHeader, 0, finsPayload, 0, FINS_HEADER_SIZE);

        // Command: Memory Area Write (01 02)
        finsPayload[10] = CMD_MEMORY_AREA_WRITE_HI;
        finsPayload[11] = CMD_MEMORY_AREA_WRITE_LO;

        // Memory area code
        finsPayload[12] = areaCode;

        // Address (big-endian)
        finsPayload[13] = (byte)((address >> 8) & 0xFF);
        finsPayload[14] = (byte)(address & 0xFF);

        // Bit offset
        finsPayload[15] = bitOffset;

        // Count (big-endian)
        finsPayload[16] = (byte)((count >> 8) & 0xFF);
        finsPayload[17] = (byte)(count & 0xFF);

        // Data
        Array.Copy(data, 0, finsPayload, 18, data.Length);

        return WrapInTcpFrame(finsPayload);
    }

    /// <summary>
    /// Wrap FINS payload in FINS/TCP header (adds 16 bytes).
    /// </summary>
    private static byte[] WrapInTcpFrame(byte[] finsPayload)
    {
        byte[] frame = new byte[TCP_HEADER_SIZE + finsPayload.Length];

        var header = new FinsTcpHeader
        {
            Length = (uint)(finsPayload.Length + 8), // payload + command(4) + error(4)
            Command = FinsTcpHeader.CMD_FINS_FRAME,
            ErrorCode = 0
        };

        Array.Copy(header.ToBytes(), 0, frame, 0, TCP_HEADER_SIZE);
        Array.Copy(finsPayload, 0, frame, TCP_HEADER_SIZE, finsPayload.Length);

        return frame;
    }

    /// <summary>
    /// Validate that a response frame echoes the request:
    /// response ICF (0xC0), command code (MRC/SRC), and SID.
    /// Guards against misaligned or stale responses being misinterpreted.
    /// </summary>
    /// <param name="requestFrame">The full FINS/TCP request frame that was sent.</param>
    /// <param name="responseFrame">The full FINS/TCP response frame received.</param>
    public static void ValidateResponseEcho(byte[] requestFrame, byte[] responseFrame)
    {
        const int finsOffset = TCP_HEADER_SIZE;
        const int minLength = finsOffset + FINS_HEADER_SIZE + 4; // + MRC/SRC + end code

        if (responseFrame.Length < minLength)
            throw new FinsException($"Response too short: {responseFrame.Length} bytes");

        byte icf = responseFrame[finsOffset];
        if (icf != ICF_RESPONSE)
            throw new FinsException($"Invalid response ICF: 0x{icf:X2} (expected 0x{ICF_RESPONSE:X2})");

        // MRC/SRC at start of FINS body must echo the request command code
        int cmdOffset = finsOffset + FINS_HEADER_SIZE;
        if (responseFrame[cmdOffset] != requestFrame[cmdOffset] ||
            responseFrame[cmdOffset + 1] != requestFrame[cmdOffset + 1])
            throw new FinsException(
                $"Response command code 0x{responseFrame[cmdOffset]:X2}{responseFrame[cmdOffset + 1]:X2} " +
                $"does not match request 0x{requestFrame[cmdOffset]:X2}{requestFrame[cmdOffset + 1]:X2}");

        int sidIndex = finsOffset + FINS_SID_OFFSET;
        if (responseFrame[sidIndex] != requestFrame[sidIndex])
            throw new FinsException(
                $"SID mismatch: request 0x{requestFrame[sidIndex]:X2}, response 0x{responseFrame[sidIndex]:X2}");
    }

    /// <summary>
    /// Parse end code from FINS response.
    /// End code is located at offset 12-13 within the FINS payload
    /// (after FINS header 10 bytes + command code 2 bytes).
    /// </summary>
    /// <returns>Tuple of (mainCode, subCode).</returns>
    public static (byte mainCode, byte subCode) ParseEndCode(byte[] response)
    {
        // Response layout: [TCP Header 16][FINS Header 10][Cmd 2][EndCode 2][Data...]
        const int endCodeOffset = TCP_HEADER_SIZE + FINS_HEADER_SIZE + 2;

        if (response.Length < endCodeOffset + 2)
            throw new ArgumentException($"Response too short to contain end code: {response.Length} bytes");

        return (response[endCodeOffset], response[endCodeOffset + 1]);
    }

    /// <summary>
    /// Extract data bytes from Memory Area Read response.
    /// Data starts after end code (2 bytes) in the FINS response.
    /// </summary>
    public static byte[] ExtractReadData(byte[] response)
    {
        // Response layout: [TCP Header 16][FINS Header 10][Cmd 2][EndCode 2][Data...]
        const int dataOffset = TCP_HEADER_SIZE + FINS_HEADER_SIZE + 2 + 2; // 30

        if (response.Length <= dataOffset)
            return Array.Empty<byte>();

        int dataLength = response.Length - dataOffset;
        byte[] data = new byte[dataLength];
        Array.Copy(response, dataOffset, data, 0, dataLength);
        return data;
    }
}
