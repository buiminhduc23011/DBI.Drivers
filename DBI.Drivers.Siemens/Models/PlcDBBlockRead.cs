namespace DBI.Drivers.Siemens;

public class PlcDBBlockRead
{
    public PlcAreaType AreaType { get; set; }
    public int AreaNumber { get; set; }
    public int Length { get; set; }
    public int StartAddress { get; set; }
}
