namespace DBI.Drivers.Siemens;

public class PlcTag
{
    public string NamePlc { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string DataType { get; set; } = string.Empty;
    public int Length { get; set; }
    public int DecimalPlaces { get; set; }
    public int MaxInputLength { get; set; }
    public object? Value { get; set; }
}
