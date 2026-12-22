namespace DBI.Drivers.Siemens;

/// <summary>
/// Abstraction over the Sharp7 S7 client so the gateway adapter can be tested without a live PLC.
/// </summary>
public interface ISiemensS7Client : IDisposable
{
    bool IsConnected { get; }
    void Connect();
    void Disconnect();
    byte[] ReadBlock(PlcDBBlockRead block);
    object? ReadValue(PlcTag tag);
    void WriteValue(PlcTag tag, object value);
}
