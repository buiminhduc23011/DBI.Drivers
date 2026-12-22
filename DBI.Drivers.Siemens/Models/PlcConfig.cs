namespace DBI.Drivers.Siemens;

public class PlcConfig
{
    public string Name { get; set; } = string.Empty;
    public string Ip { get; set; } = "127.0.0.1";
    public short Slot { get; set; } = 0;
    public short Rack { get; set; } = 0;
    public bool UseTsapConnection { get; set; } = true;
    public string LocalTsap { get; set; } = "0200";
    public string RemoteTsap { get; set; } = "0200";
    public int ScanRate { get; set; } = 1000;
    public bool EnablePlcDebugLog { get; set; }

    public List<PlcTag> Tags { get; set; } = new();
    public List<PlcDBBlockRead> BlockTags { get; set; } = new();
}
