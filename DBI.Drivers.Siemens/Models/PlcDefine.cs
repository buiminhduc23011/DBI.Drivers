namespace DBI.Drivers.Siemens;

public static class PlcDefine
{
    public static int DataType(string dataType, int length = 0)
    {
        return dataType.ToLowerInvariant() switch
        {
            "bool" => 1,
            "byte" => 1,
            "int" or "int16" or "word" or "uint" or "uint16" => 2,
            "dint" or "int32" or "udint" or "uint32" or "dword" or "real" => 4,
            "lreal" or "double" => 8,
            "string" => length + 2,
            "bytearray" => Math.Max(1, length),
            _ => 1
        };
    }
}
