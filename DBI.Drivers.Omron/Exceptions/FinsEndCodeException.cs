namespace DBI.Drivers.Omron.Exceptions;

/// <summary>
/// Exception for FINS command end code errors.
/// Contains main code and sub code with descriptive lookup.
/// </summary>
public class FinsEndCodeException : FinsException
{
    /// <summary>FINS main error code.</summary>
    public byte MainCode { get; }

    /// <summary>FINS sub error code.</summary>
    public byte SubCode { get; }

    public FinsEndCodeException(byte mainCode, byte subCode)
        : base(GetMessage(mainCode, subCode))
    {
        MainCode = mainCode;
        SubCode = subCode;
    }

    public FinsEndCodeException(byte mainCode, byte subCode, string message)
        : base(message)
    {
        MainCode = mainCode;
        SubCode = subCode;
    }

    /// <summary>
    /// Lookup table for FINS end code descriptions.
    /// Reference: Omron W342-E1 FINS Commands Reference Manual.
    /// </summary>
    public static string GetMessage(byte mainCode, byte subCode)
    {
        return (mainCode, subCode) switch
        {
            (0x00, 0x00) => "Normal completion",
            (0x00, 0x01) => "Service was interrupted",
            (0x01, 0x01) => "Local node not in network",
            (0x01, 0x02) => "Token timeout",
            (0x01, 0x03) => "Retries failed",
            (0x01, 0x04) => "Too many send frames",
            (0x01, 0x05) => "Node address range error",
            (0x01, 0x06) => "Node address duplication",
            (0x02, 0x01) => "Destination node not in network",
            (0x02, 0x02) => "Unit missing",
            (0x02, 0x03) => "Third node missing",
            (0x02, 0x04) => "Destination node busy",
            (0x02, 0x05) => "Response timeout",
            (0x03, 0x01) => "Communications controller error",
            (0x03, 0x02) => "CPU unit error",
            (0x03, 0x03) => "Controller error",
            (0x03, 0x04) => "Unit number error",
            (0x04, 0x01) => "Undefined command",
            (0x04, 0x02) => "Not supported by model/version",
            (0x05, 0x01) => "Destination address setting error",
            (0x05, 0x02) => "No routing tables",
            (0x05, 0x03) => "Routing table error",
            (0x05, 0x04) => "Too many relays",
            (0x10, 0x01) => "Command too long",
            (0x10, 0x02) => "Command too short",
            (0x10, 0x03) => "Elements/data don't agree",
            (0x10, 0x04) => "Command format error",
            (0x10, 0x05) => "Header error",
            (0x11, 0x01) => "Area classification missing",
            (0x11, 0x02) => "Access size error",
            (0x11, 0x03) => "Address range error",
            (0x11, 0x04) => "Address range exceeded",
            (0x11, 0x06) => "Program missing",
            (0x11, 0x09) => "Relational error",
            (0x11, 0x0A) => "Duplicate data access",
            (0x11, 0x0B) => "Response too long",
            (0x11, 0x0C) => "Parameter error",
            (0x20, 0x02) => "Protected/Read-only",
            (0x21, 0x01) => "Not executable in current mode",
            (0x21, 0x02) => "Not executable: not possible to execute",
            (0x22, 0x01) => "Already in requested mode",
            (0x22, 0x02) => "Mode not changeable",
            (0x23, 0x01) => "Not executable: UM write-protected",
            (0x25, 0x02) => "Cannot change because of file operation",
            (0x26, 0x01) => "Not possible due to memory card operation",
            _ => $"Unknown FINS error: main=0x{mainCode:X2}, sub=0x{subCode:X2}"
        };
    }
}
