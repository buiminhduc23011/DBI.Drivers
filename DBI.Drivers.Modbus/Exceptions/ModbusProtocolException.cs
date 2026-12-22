namespace DBI.Drivers.Modbus.Exceptions;

/// <summary>A valid Modbus exception response from the remote device.</summary>
public class ModbusProtocolException : ModbusCommunicationException
{
    public byte FunctionCode { get; }
    public byte ExceptionCode { get; }
    public string Description => Describe(ExceptionCode);

    public ModbusProtocolException(byte functionCode, byte exceptionCode)
        : base($"Modbus exception 0x{exceptionCode:X2} ({Describe(exceptionCode)}) for function 0x{functionCode:X2}")
    {
        FunctionCode = functionCode;
        ExceptionCode = exceptionCode;
    }

    private static string Describe(byte code) => code switch
    {
        0x01 => "Illegal function",
        0x02 => "Illegal data address",
        0x03 => "Illegal data value",
        0x04 => "Server device failure",
        0x05 => "Acknowledge",
        0x06 => "Server device busy",
        0x07 => "Negative acknowledge",
        0x08 => "Memory parity error",
        0x09 => "Reserved exception code",
        0x0a => "Gateway path unavailable",
        0x0b => "Gateway target failed to respond",
        _ => "Unknown exception code"
    };
}
